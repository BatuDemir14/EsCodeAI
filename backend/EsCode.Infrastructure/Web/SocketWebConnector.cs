using System.Net;
using System.Net.Sockets;

namespace EsCode.Infrastructure.Web;

/// <summary>Connects a TCP socket to exactly the given address and port.</summary>
public sealed class SocketWebConnector : IWebConnector
{
    public async ValueTask<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken ct)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
