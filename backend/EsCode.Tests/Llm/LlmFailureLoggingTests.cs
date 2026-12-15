using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;
using EsCode.Tests.Completion;
using Microsoft.Extensions.Logging;

namespace EsCode.Tests.Llm;

/// <summary>Every failed provider call leaves one structured warning, and nothing secret ever reaches the log.</summary>
public sealed class LlmFailureLoggingTests : IDisposable
{
    private const string FakeKey = "sk-test-FAKEKEY0123456789abcdef";
    private const string FakeGoogleKey = "AIzaFAKEFAKEFAKEFAKEFAKEFAKE12345";
    private const string PromptText = "PROMPT-SECRET: the contents of src/secret-file.ts";

    private readonly FakeLlmHttpHandler _handler = new();
    private readonly RecordingWait _wait = new();

    public void Dispose() => _handler.Dispose();

    private static LlmCompletionRequest Request(LlmProviderKind kind = LlmProviderKind.OpenAiCompatible, string apiKey = FakeKey) => new(
        new LlmProviderConfig { Id = "gemini", Kind = kind, BaseUrl = "http://provider.test/v1" },
        apiKey,
        "gemini-flash-latest",
        [new LlmChatMessage("system", "You are EsCode."), new LlmChatMessage("user", PromptText)],
        null);

    private static async Task DrainAsync(IAsyncEnumerable<LlmStreamChunk> stream)
    {
        await foreach (var _ in stream)
        {
        }
    }

    [Fact]
    public async Task OverloadedRetries_LogOneWarningPerAttempt_WithProviderModelKindStatusAttemptAndElapsed()
    {
        var logger = new ListLogger<OpenAiCompatibleLlmClient>();
        var client = new OpenAiCompatibleLlmClient(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync, maxAttempts: 2), logger);
        _handler
            .EnqueueStatus(503, "{\"error\":{\"code\":503,\"message\":\"This model is currently experiencing high demand.\"}}")
            .EnqueueStatus(503, "{\"error\":{\"code\":503,\"message\":\"This model is currently experiencing high demand.\"}}");

        var error = await Assert.ThrowsAsync<LlmApiException>(() => DrainAsync(client.StreamChatAsync(Request())));

        Assert.Equal(LlmErrorKind.Overloaded, error.Kind);
        var lines = logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Contains("provider gemini, model gemini-flash-latest, kind Overloaded, HTTP status 503", l));
        Assert.Contains("attempt 1, elapsed ", lines[0]);
        Assert.Contains("attempt 2, elapsed ", lines[1]);
        Assert.All(lines, l => Assert.Contains("high demand", l));
    }

    [Fact]
    public async Task FirstByteTimeout_IsLoggedAsANoResponseFailureWithoutStatus()
    {
        var logger = new ListLogger<OpenAiCompatibleLlmClient>();
        var client = new OpenAiCompatibleLlmClient(
            new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync), logger, firstByteTimeout: TimeSpan.FromMilliseconds(50));
        _handler.EnqueueResponse(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });

        await Assert.ThrowsAsync<LlmApiException>(() => DrainAsync(client.StreamChatAsync(Request())));

        var line = Assert.Single(logger.Entries).Message;
        Assert.Contains("kind NoResponse, HTTP status none, attempt 1", line);
        Assert.Contains("first-byte timeout", line);
    }

    [Fact]
    public async Task KeysHeadersAndPromptText_NeverAppearInTheLog_EvenWhenTheProviderEchoesThem()
    {
        var logger = new ListLogger<OpenAiCompatibleLlmClient>();
        var client = new OpenAiCompatibleLlmClient(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync, maxAttempts: 1), logger);
        _handler
            .EnqueueStatus(401, $"{{\"error\":{{\"message\":\"Incorrect API key provided: {FakeKey}. Header: Bearer {FakeKey}\"}}}}")
            .EnqueueStatus(404, $"{{\"error\":{{\"message\":\"model not found; key={FakeGoogleKey}\"}}}}")
            .EnqueueStatus(400, "{\"error\":{\"message\":\"Invalid tools\"}}");

        await Assert.ThrowsAsync<LlmApiException>(() => DrainAsync(client.StreamChatAsync(Request())));
        await Assert.ThrowsAsync<LlmApiException>(() => DrainAsync(client.StreamChatAsync(Request(apiKey: FakeGoogleKey))));
        await Assert.ThrowsAsync<LlmApiException>(() => DrainAsync(client.StreamChatAsync(Request())));

        var anthropicLogger = new ListLogger<AnthropicLlmClient>();
        var anthropic = new AnthropicLlmClient(new HttpClient(_handler), new LlmRetryPolicy(_wait.WaitAsync, maxAttempts: 1), anthropicLogger);
        _handler.EnqueueStatus(500, $"internal error for {FakeKey}");
        await Assert.ThrowsAsync<LlmApiException>(() => DrainAsync(anthropic.StreamChatAsync(Request(LlmProviderKind.Anthropic))));

        var all = logger.Entries.Concat(anthropicLogger.Entries).Select(e => e.Message).ToList();
        Assert.True(all.Count >= 4, string.Join("\n", all));
        foreach (var line in all)
        {
            Assert.DoesNotContain(FakeKey, line);
            Assert.DoesNotContain(FakeGoogleKey, line);
            Assert.DoesNotContain("PROMPT-SECRET", line);
            Assert.DoesNotContain("secret-file", line);
            Assert.DoesNotContain("You are EsCode", line);
            Assert.DoesNotContain("Authorization", line, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains(all, l => l.Contains("kind Auth, HTTP status 401") && l.Contains("[redacted]"));
        Assert.Contains(all, l => l.Contains("kind ModelUnavailable, HTTP status 404"));
        Assert.Contains(all, l => l.Contains("kind Unknown, HTTP status 500"));
    }

    [Fact]
    public void ProviderMessage_IsCutTo300Characters_OnOneLine()
    {
        var sanitized = LlmFailureLog.Sanitize(new string('x', 500) + "\nline two");

        Assert.Equal(303, sanitized.Length);
        Assert.EndsWith("...", sanitized);
        Assert.DoesNotContain('\n', LlmFailureLog.Sanitize("a\nb\r\nc"));
    }
}
