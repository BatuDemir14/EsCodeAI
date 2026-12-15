using System.Net;
using System.Text;

namespace EsCode.Tests.Web;

/// <summary>Answers search API requests in memory and records them (URL, headers, body). No network.</summary>
internal sealed class FakeSearchHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

    public FakeSearchHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    public FakeSearchHttpHandler(string json, HttpStatusCode status = HttpStatusCode.OK)
        : this(_ => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") })
    {
    }

    public List<(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, string Body)> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        lock (Requests)
        {
            Requests.Add((request.Method, request.RequestUri!, headers, body));
        }
        return _respond(request);
    }

    public static string BraveJson(int count, string urlPrefix = "https://docs.example/page") =>
        "{\"web\":{\"results\":[" +
        string.Join(",", Enumerable.Range(1, count).Select(i =>
            $"{{\"title\":\"Result <strong>{i}</strong>\",\"url\":\"{urlPrefix}{i}\",\"description\":\"Snippet {i} &amp; more\",\"page_age\":\"2026-01-0{(i % 9) + 1}\"}}")) +
        "]}}";
}
