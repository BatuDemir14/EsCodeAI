using System.Net;
using System.Text;

namespace EsCode.Tests.Llm;

/// <summary>Scripted provider: each enqueued entry answers one HTTP request; request bodies are recorded.</summary>
public sealed class FakeLlmHttpHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _script = new();

    public List<string> RequestBodies { get; } = new();
    public List<Uri?> RequestUris { get; } = new();
    public int RequestCount => RequestBodies.Count;

    public FakeLlmHttpHandler EnqueueStatus(int status, string body = "{}", TimeSpan? retryAfter = null)
    {
        return EnqueueResponse(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            if (retryAfter.HasValue)
            {
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retryAfter.Value);
            }
            return response;
        });
    }

    /// <summary>A 200 response streaming the given text as OpenAI-compatible SSE content deltas.</summary>
    public FakeLlmHttpHandler EnqueueOpenAiText(params string[] deltas)
    {
        var sse = new StringBuilder();
        foreach (var delta in deltas)
        {
            var payload = System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = delta } } } });
            sse.Append("data: ").Append(payload).Append("\n\n");
        }
        sse.Append("data: [DONE]\n\n");
        return EnqueueSse(sse.ToString());
    }

    public FakeLlmHttpHandler EnqueueSse(string sseBody)
    {
        return EnqueueResponse(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sseBody, Encoding.UTF8, "text/event-stream")
        });
    }

    public FakeLlmHttpHandler EnqueueResponse(Func<HttpRequestMessage, HttpResponseMessage> respond)
        => EnqueueResponse((request, _) => Task.FromResult(respond(request)));

    /// <summary>For responses that depend on time or cancellation (e.g. a provider that never answers).</summary>
    public FakeLlmHttpHandler EnqueueResponse(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        _script.Enqueue(respond);
        return this;
    }

    public FakeLlmHttpHandler EnqueueException(Exception exception)
    {
        return EnqueueResponse((_, _) => Task.FromException<HttpResponseMessage>(exception));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestUris.Add(request.RequestUri);
        RequestBodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));

        if (!_script.TryDequeue(out var respond))
        {
            throw new InvalidOperationException($"FakeLlmHttpHandler: unexpected request #{RequestCount}.");
        }
        return await respond(request, cancellationToken);
    }
}
