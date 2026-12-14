using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using EsCode.Infrastructure.Web;

namespace EsCode.Tests.Web;

/// <summary>
/// A tiny HTTP/1.1 server that lives in memory: it is the <see cref="IWebConnector"/> of the fetcher under test,
/// so every "connection" is a pair of pipes and no socket or port is ever opened. It records which address each
/// connection was made to and every request it received; a handler writes the raw response.
/// </summary>
internal sealed class InMemoryWebServer : IWebConnector
{
    private readonly Func<InMemoryWebRequest, Stream, CancellationToken, Task> _handler;

    public InMemoryWebServer(Func<InMemoryWebRequest, Stream, CancellationToken, Task> handler) => _handler = handler;

    public ConcurrentQueue<IPEndPoint> Connections { get; } = new();
    public ConcurrentQueue<InMemoryWebRequest> Requests { get; } = new();

    public ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken ct)
    {
        Connections.Enqueue(endpoint);
        var toServer = new Pipe();
        var toClient = new Pipe();
        var serverIn = toServer.Reader.AsStream();
        var serverOut = toClient.Writer.AsStream();
        _ = Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                var request = await ReadRequestAsync(endpoint, serverIn, cts.Token);
                if (request is null) return;
                Requests.Enqueue(request);
                await _handler(request, serverOut, cts.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException)
            {
                // The client went away; nothing to do.
            }
            finally
            {
                await toClient.Writer.CompleteAsync();
                await toServer.Reader.CompleteAsync();
            }
        }, CancellationToken.None);
        return ValueTask.FromResult<Stream>(new DuplexPipeStream(toClient.Reader, toServer.Writer));
    }

    /// <summary>Writes a complete response with Content-Length (unless <paramref name="omitLength"/>) and closes.</summary>
    public static async Task RespondAsync(
        Stream output,
        int status,
        string? contentType,
        byte[] body,
        IDictionary<string, string>? headers = null,
        bool omitLength = false,
        CancellationToken ct = default)
    {
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(" X\r\n");
        if (contentType is not null) head.Append("Content-Type: ").Append(contentType).Append("\r\n");
        if (!omitLength) head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        foreach (var (k, v) in headers ?? new Dictionary<string, string>())
        {
            head.Append(k).Append(": ").Append(v).Append("\r\n");
        }
        head.Append("Connection: close\r\n\r\n");
        await output.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);
        await output.WriteAsync(body, ct);
        await output.FlushAsync(ct);
    }

    public static Task RespondTextAsync(Stream output, string contentType, string body, CancellationToken ct = default) =>
        RespondAsync(output, 200, contentType, Encoding.UTF8.GetBytes(body), ct: ct);

    public static Task RedirectAsync(Stream output, string location, IDictionary<string, string>? extra = null, CancellationToken ct = default)
    {
        var headers = new Dictionary<string, string>(extra ?? new Dictionary<string, string>()) { ["Location"] = location };
        return RespondAsync(output, 302, "text/plain", [], headers, ct: ct);
    }

    private static async Task<InMemoryWebRequest?> ReadRequestAsync(IPEndPoint endpoint, Stream input, CancellationToken ct)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 64 * 1024)
        {
            if (await input.ReadAsync(one, ct) == 0) return null;
            bytes.Add(one[0]);
            int n = bytes.Count;
            if (n >= 4 && bytes[n - 4] == '\r' && bytes[n - 3] == '\n' && bytes[n - 2] == '\r' && bytes[n - 1] == '\n') break;
        }
        var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var first = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return new InMemoryWebRequest(endpoint, first[0], first[1], headers);
    }
}
