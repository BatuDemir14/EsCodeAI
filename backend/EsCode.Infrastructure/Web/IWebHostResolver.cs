using System.Net;

namespace EsCode.Infrastructure.Web;

/// <summary>Resolves a host name to its addresses. Replaced by a fake in tests, so no test does a DNS lookup.</summary>
public interface IWebHostResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct);
}
