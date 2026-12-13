using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Llm;

/// <summary>
/// The real OpenAI-compatible / Anthropic HTTP clients over a scripted <see cref="FakeLlmHttpHandler"/>:
/// transient failures are retried before any content streamed, permanent ones are not, and exhausted
/// retries surface as a typed <c>error</c> event without raw provider JSON in the user-facing text.
/// </summary>
public sealed class LlmRetryIntegrationTests : IDisposable
{
    private const string QuotaBody =
        "[{ \"error\": { \"code\": 429, \"message\": \"Quota exceeded. Please retry in 82.145387ms.\", \"status\": \"RESOURCE_EXHAUSTED\" } }]";

    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();

    public void Dispose() => _handler.Dispose();

    private OpenAiCompatibleLlmClient OpenAiClient() =>
        new(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));

    private static LlmCompletionRequest Request(List<LlmToolDefinition>? tools = null) => new(
        new LlmProviderConfig { Id = "p", Kind = LlmProviderKind.OpenAiCompatible, BaseUrl = "http://provider.test/v1" },
        string.Empty,
        "model-x",
        [new LlmChatMessage("user", "Hi")],
        tools);

    private static async Task<List<LlmStreamChunk>> CollectAsync(IAsyncEnumerable<LlmStreamChunk> stream)
    {
        var chunks = new List<LlmStreamChunk>();
        await foreach (var chunk in stream) chunks.Add(chunk);
        return chunks;
    }

    private async Task<(List<AgentStreamEvent> Events, ChatSession? Session, AgentJob Job)> RunTurnAsync()
    {
        using var host = new AgentTestHost(llmClient: OpenAiClient());
        var sessionId = "sess-" + Guid.NewGuid().ToString("N")[..8];
        var events = await AgentTestHost.CollectAsync(host.Get<IAgentOrchestrator>().RunChatTurnAsync(
            new ChatTurnRequest(sessionId, "What is EsCode?", "ask", "local-lmstudio", "mock-model", host.Workspace)));
        var session = await host.Get<IChatRepository>().GetSessionAsync(sessionId);
        var job = host.Get<IMultiAgentManager>().GetJobs().First(j => j.SessionId == sessionId && j.ParentJobId is null);
        return (events, session, job);
    }

    [Fact]
    public async Task TwoOverloadedResponsesThenSuccess_CompletesTheTurn_WithExactlyThreeRequests()
    {
        _handler
            .EnqueueStatus(503, "{\"error\":{\"code\":503,\"message\":\"The model is overloaded due to high demand.\"}}")
            .EnqueueStatus(503, "{\"error\":{\"code\":503,\"message\":\"The model is overloaded due to high demand.\"}}")
            .EnqueueOpenAiText("EsCode is ", "an AI coding IDE.");

        var (events, session, job) = await RunTurnAsync();

        Assert.Equal(3, _handler.RequestCount);
        Assert.DoesNotContain(events, e => e.Type == "error");
        Assert.Equal("done", events[^1].Type);
        Assert.Equal(AgentTaskStatus.Completed, job.Status);

        var retries = events.Where(e => e.Type == "retrying").Select(e => e.Retry!).ToList();
        Assert.Equal([2, 3], retries.Select(r => r.Attempt));
        Assert.All(retries, r => Assert.Equal(("Overloaded", 4), (r.Kind, r.MaxAttempts)));
        Assert.Equal([1d, 2d], retries.Select(r => r.DelaySeconds));
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], _wait.Delays);

        var assistant = Assert.Single(session!.Messages, m => m.Role == "assistant");
        Assert.Equal("EsCode is an AI coding IDE.", assistant.Content);
    }

    [Fact]
    public async Task FiveRateLimitResponses_GiveUpAfterFourAttempts_WithRateLimitErrorEvent()
    {
        for (var i = 0; i < 5; i++)
        {
            _handler.EnqueueStatus(429, QuotaBody);
        }

        var (events, session, job) = await RunTurnAsync();

        Assert.Equal(4, _handler.RequestCount);
        Assert.Equal(3, events.Count(e => e.Type == "retrying"));
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], _wait.Delays);

        var error = Assert.Single(events, e => e.Type == "error");
        Assert.Same(error, events[^1]);
        Assert.NotNull(error.Error);
        Assert.Equal("RateLimit", error.Error!.Kind);
        Assert.Equal("Model sağlayıcısının istek limiti doldu. 4 kez denendi.", error.Error.UserMessage);
        Assert.Equal(error.Error.UserMessage, error.Text);
        Assert.Contains("RESOURCE_EXHAUSTED", error.Error.Detail);
        Assert.DoesNotContain("RESOURCE_EXHAUSTED", error.Error.UserMessage);

        Assert.Equal(AgentTaskStatus.Failed, job.Status);
        Assert.Equal(error.Error.UserMessage, job.ResultSummary);
        Assert.DoesNotContain(job.Logs, l => l.Contains("RESOURCE_EXHAUSTED"));
        Assert.DoesNotContain(session?.Messages ?? [], m => m.Content.Contains("RESOURCE_EXHAUSTED"));
    }

    [Fact]
    public async Task ProviderRetryAfterHeader_LongerThanBackoff_IsHonoured()
    {
        _handler.EnqueueStatus(429, "{}", retryAfter: TimeSpan.FromSeconds(12)).EnqueueOpenAiText("ok");

        var chunks = await CollectAsync(OpenAiClient().StreamChatAsync(Request()));

        Assert.Equal(2, _handler.RequestCount);
        Assert.Equal([TimeSpan.FromSeconds(12)], _wait.Delays);
        Assert.Equal(new LlmRetryNotice(2, 4, 12, LlmErrorKind.RateLimit), chunks[0].Retry);
        Assert.Equal("ok", chunks[1].ContentDelta);
    }

    [Theory]
    [InlineData(401, LlmErrorKind.Auth)]
    [InlineData(403, LlmErrorKind.Auth)]
    [InlineData(400, LlmErrorKind.BadRequest)]
    public async Task AuthAndBadRequest_AreNotRetried(int status, LlmErrorKind expected)
    {
        _handler.EnqueueStatus(status, "{\"error\":\"nope\"}");

        var error = await Assert.ThrowsAsync<LlmApiException>(() => CollectAsync(OpenAiClient().StreamChatAsync(Request())));

        Assert.Equal(expected, error.Kind);
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(1, error.Attempts);
        Assert.Equal(1, _handler.RequestCount);
        Assert.Empty(_wait.Delays);
    }

    [Fact]
    public async Task ConnectionRefused_IsRetriedAsNetwork_ThenSucceeds()
    {
        _handler
            .EnqueueException(new HttpRequestException("Connection refused (provider.test:80)"))
            .EnqueueOpenAiText("ok");

        var chunks = await CollectAsync(OpenAiClient().StreamChatAsync(Request()));

        Assert.Equal(2, _handler.RequestCount);
        Assert.Equal(LlmErrorKind.Network, chunks[0].Retry!.Kind);
        Assert.Equal("ok", chunks[1].ContentDelta);
    }

    [Fact]
    public async Task StreamThatBreaksAfterContentStarted_IsNotReplayed()
    {
        _handler.EnqueueResponse(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StreamContent(new BreakingStream(
                "data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n"))
        });

        var chunks = new List<LlmStreamChunk>();
        var error = await Assert.ThrowsAsync<LlmApiException>(async () =>
        {
            await foreach (var chunk in OpenAiClient().StreamChatAsync(Request())) chunks.Add(chunk);
        });

        Assert.Equal(LlmErrorKind.Network, error.Kind);
        Assert.Equal("partial", Assert.Single(chunks).ContentDelta);
        Assert.Equal(1, _handler.RequestCount);
        Assert.Empty(_wait.Delays);
    }

    [Fact]
    public async Task Cancellation_DuringRetryWait_StopsWithoutAnotherRequest()
    {
        using var cts = new CancellationTokenSource();
        _handler.EnqueueStatus(503, "busy");
        var client = new OpenAiCompatibleLlmClient(new HttpClient(_handler), new LlmRetryPolicy((_, ct) =>
        {
            cts.Cancel();
            return Task.FromCanceled(ct);
        }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CollectAsync(client.StreamChatAsync(Request(), cts.Token)));
        Assert.Equal(1, _handler.RequestCount);
    }

    [Fact]
    public async Task AnthropicClient_RetriesOverloaded_AndThrowsTypedAuthError()
    {
        var client = new AnthropicLlmClient(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync));
        var request = Request() with
        {
            Provider = new LlmProviderConfig { Id = "a", Kind = LlmProviderKind.Anthropic, BaseUrl = "http://anthropic.test" }
        };

        _handler
            .EnqueueStatus(529, "{\"type\":\"error\",\"error\":{\"type\":\"overloaded_error\"}}")
            .EnqueueSse("data: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"hi\"}}\n\n");

        var chunks = await CollectAsync(client.StreamChatAsync(request));
        Assert.Equal(LlmErrorKind.Overloaded, chunks[0].Retry!.Kind);
        Assert.Equal("hi", chunks[1].ContentDelta);
        Assert.Equal(2, _handler.RequestCount);

        _handler.EnqueueStatus(401, "{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\"}}");
        var error = await Assert.ThrowsAsync<LlmApiException>(() => CollectAsync(client.StreamChatAsync(request)));
        Assert.Equal(LlmErrorKind.Auth, error.Kind);
        Assert.Equal(3, _handler.RequestCount);
    }

    /// <summary>Yields its text once, then fails like a dropped connection.</summary>
    private sealed class BreakingStream(string text) : Stream
    {
        private readonly byte[] _bytes = System.Text.Encoding.UTF8.GetBytes(text);
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= _bytes.Length) throw new IOException("Connection reset by peer");
            var n = Math.Min(count, _bytes.Length - _position);
            Array.Copy(_bytes, _position, buffer, offset, n);
            _position += n;
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
