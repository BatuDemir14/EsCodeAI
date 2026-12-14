using System.Net;

namespace EsCode.Tests.Web;

/// <summary>One HTTP request as the in-memory server received it, with the address the client connected to.</summary>
internal sealed record InMemoryWebRequest(IPEndPoint ConnectedTo, string Method, string Target, Dictionary<string, string> Headers)
{
    public string Host => Headers.TryGetValue("Host", out var h) ? h : string.Empty;
}
