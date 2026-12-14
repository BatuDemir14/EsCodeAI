using System.Net;

namespace EsCode.Infrastructure.Web;

/// <summary>Resolves host names with the operating system resolver.</summary>
public sealed class DnsWebHostResolver : IWebHostResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) => Dns.GetHostAddressesAsync(host, ct);
}
