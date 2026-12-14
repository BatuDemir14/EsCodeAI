using System.Net;
using EsCode.Infrastructure.Web;

namespace EsCode.Tests.Web;

/// <summary>Answers host lookups from a function of (host, how many times that host was asked before). No DNS.</summary>
internal sealed class FakeWebHostResolver : IWebHostResolver
{
    private readonly Func<string, int, IPAddress[]> _answer;
    private readonly Dictionary<string, int> _calls = new(StringComparer.OrdinalIgnoreCase);

    public FakeWebHostResolver(Func<string, int, IPAddress[]> answer) => _answer = answer;

    public FakeWebHostResolver(IDictionary<string, string> table)
        : this((host, _) => table.TryGetValue(host, out var ip) ? [IPAddress.Parse(ip)] : throw new System.Net.Sockets.SocketException(11001))
    {
    }

    public List<string> Lookups { get; } = new();

    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        lock (_calls)
        {
            Lookups.Add(host);
            _calls.TryGetValue(host, out var n);
            _calls[host] = n + 1;
            return Task.FromResult(_answer(host, n));
        }
    }
}
