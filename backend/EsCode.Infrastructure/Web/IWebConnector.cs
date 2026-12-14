using System.Net;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// Opens the connection for one <c>web_fetch</c> request to an address that was already checked. Replaced in
/// tests by an in-memory server, so no test opens a socket.
/// </summary>
public interface IWebConnector
{
    ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken ct);
}
