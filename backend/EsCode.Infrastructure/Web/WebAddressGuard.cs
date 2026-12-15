using System.Net;
using System.Net.NetworkInformation;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// Resolves the host of a URL and decides which address <c>web_fetch</c> connects to. Every address the name
/// resolves to must be public (<see cref="IpAddressClassifier"/>) and must not be one of this machine's own
/// interface addresses; otherwise the URL is refused. The caller then connects to exactly the returned address,
/// so a second, different DNS answer (rebinding) is never used.
/// </summary>
public sealed class WebAddressGuard
{
    private readonly IWebHostResolver _resolver;
    private readonly Func<IReadOnlyCollection<IPAddress>> _localAddresses;

    public WebAddressGuard(IWebHostResolver resolver, Func<IReadOnlyCollection<IPAddress>>? localAddresses = null)
    {
        _resolver = resolver;
        _localAddresses = localAddresses ?? MachineAddresses;
    }

    /// <summary>The address to connect to, or null with a reason when the host must not be contacted.</summary>
    public async Task<(IPAddress? Address, string Reason)> ResolveAsync(Uri uri, CancellationToken ct)
    {
        var host = uri.IdnHost.Trim('[', ']');
        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await _resolver.ResolveAsync(host, ct);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
            {
                return (null, $"The host '{host}' could not be resolved.");
            }
        }

        if (addresses.Length == 0)
        {
            return (null, $"The host '{host}' could not be resolved.");
        }

        foreach (var address in addresses)
        {
            var reason = CheckAddress(address);
            if (reason is not null)
            {
                return (null, $"The host '{host}' resolves to a blocked address ({reason}); SSRF protection.");
            }
        }
        return (addresses[0], string.Empty);
    }

    /// <summary>For a URL whose host is an IP literal: why it is refused, or null. Host names give null (no lookup).</summary>
    public string? CheckLiteral(Uri uri)
    {
        if (!IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var literal)) return null;
        var reason = CheckAddress(literal);
        return reason is null ? null : $"The address {literal} is blocked ({reason}); SSRF protection.";
    }

    /// <summary>Why the address must not be contacted, or null when it may be.</summary>
    public string? CheckAddress(IPAddress address)
    {
        var reason = IpAddressClassifier.GetBlockReason(address);
        if (reason is not null) return reason;
        var candidate = Canonical(address);
        return _localAddresses().Any(local => Canonical(local).SequenceEqual(candidate)) ? "an address of this machine" : null;
    }

    /// <summary>Address bytes with IPv4-mapped IPv6 reduced to IPv4 and the IPv6 scope id ignored.</summary>
    private static byte[] Canonical(IPAddress address) =>
        (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();

    private static List<IPAddress> MachineAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .ToList();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            return [];
        }
    }
}
