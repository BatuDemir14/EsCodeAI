using System.Net;
using System.Net.Sockets;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// Decides whether an IP address is a public unicast address that <c>web_fetch</c> may connect to. Everything
/// else is refused: loopback, private (RFC 1918), carrier-grade NAT, link-local (cloud metadata
/// <c>169.254.169.254</c> included), unique-local, site-local, multicast, unspecified, documentation, benchmark
/// and reserved ranges, and IPv6 forms that carry an IPv4 address (mapped, compatible, NAT64, 6to4) when the
/// carried address is refused. Works on the parsed <see cref="IPAddress"/>, so decimal, octal, hexadecimal and
/// short spellings of an address cannot slip past it.
/// </summary>
public static class IpAddressClassifier
{
    private static readonly (byte[] Prefix, int Bits, string Name)[] BlockedV4 =
    [
        ([0, 0, 0, 0], 8, "this-network (0.0.0.0/8)"),
        ([10, 0, 0, 0], 8, "private (10.0.0.0/8)"),
        ([100, 64, 0, 0], 10, "carrier-grade NAT (100.64.0.0/10)"),
        ([127, 0, 0, 0], 8, "loopback (127.0.0.0/8)"),
        ([169, 254, 0, 0], 16, "link-local / cloud metadata (169.254.0.0/16)"),
        ([172, 16, 0, 0], 12, "private (172.16.0.0/12)"),
        ([192, 0, 0, 0], 24, "IETF protocol assignments (192.0.0.0/24)"),
        ([192, 0, 2, 0], 24, "documentation (192.0.2.0/24)"),
        ([192, 88, 99, 0], 24, "6to4 relay anycast (192.88.99.0/24)"),
        ([192, 168, 0, 0], 16, "private (192.168.0.0/16)"),
        ([198, 18, 0, 0], 15, "benchmarking (198.18.0.0/15)"),
        ([198, 51, 100, 0], 24, "documentation (198.51.100.0/24)"),
        ([203, 0, 113, 0], 24, "documentation (203.0.113.0/24)"),
        ([224, 0, 0, 0], 4, "multicast (224.0.0.0/4)"),
        ([240, 0, 0, 0], 4, "reserved / broadcast (240.0.0.0/4)"),
    ];

    private static readonly (byte[] Prefix, int Bits, string Name)[] BlockedV6 =
    [
        ([0x00, 0x64, 0xff, 0x9b, 0x00, 0x01], 48, "local NAT64 (64:ff9b:1::/48)"),
        ([0x01, 0x00, 0, 0, 0, 0, 0, 0], 64, "discard-only (100::/64)"),
        ([0x20, 0x01, 0x00, 0x00], 23, "IETF protocol assignments incl. Teredo (2001::/23)"),
        ([0x20, 0x01, 0x0d, 0xb8], 32, "documentation (2001:db8::/32)"),
        ([0x3f, 0xff], 20, "documentation (3fff::/20)"),
        ([0xfc], 7, "unique-local (fc00::/7)"),
        ([0xfe, 0x80], 10, "link-local (fe80::/10)"),
        ([0xfe, 0xc0], 10, "site-local (fec0::/10)"),
        ([0xff], 8, "multicast (ff00::/8)"),
    ];

    private static readonly byte[] Nat64Prefix = [0x00, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Returns why the address is refused, or null when it is a public unicast address.</summary>
    public static string? GetBlockReason(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return MatchV4(address.GetAddressBytes());
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return "not an IPv4 or IPv6 address";
        }

        var b = address.GetAddressBytes();
        if (b.All(x => x == 0)) return "unspecified (::)";
        if (address.Equals(IPAddress.IPv6Loopback)) return "loopback (::1)";

        // ::ffff:a.b.c.d (mapped) and ::a.b.c.d (deprecated compatible) carry an IPv4 address.
        if (b.Take(10).All(x => x == 0) && ((b[10] == 0xff && b[11] == 0xff) || (b[10] == 0 && b[11] == 0)))
        {
            return Embedded(b, 12, "IPv4-mapped/compatible IPv6") ?? (b[10] == 0 ? "IPv4-compatible IPv6 (::/96)" : null);
        }
        if (b.AsSpan(0, 12).SequenceEqual(Nat64Prefix))
        {
            return Embedded(b, 12, "NAT64 (64:ff9b::/96)");
        }
        if (b[0] == 0x20 && b[1] == 0x02)
        {
            return Embedded(b, 2, "6to4 (2002::/16)");
        }

        foreach (var (prefix, bits, name) in BlockedV6)
        {
            if (Matches(b, prefix, bits)) return name;
        }
        return null;
    }

    public static bool IsPublic(IPAddress address) => GetBlockReason(address) is null;

    private static string? Embedded(byte[] v6, int offset, string form)
    {
        var inner = MatchV4(v6.AsSpan(offset, 4).ToArray());
        return inner is null ? null : $"{form} of {inner}";
    }

    private static string? MatchV4(byte[] b)
    {
        foreach (var (prefix, bits, name) in BlockedV4)
        {
            if (Matches(b, prefix, bits)) return name;
        }
        return null;
    }

    private static bool Matches(byte[] address, byte[] prefix, int bits)
    {
        for (int i = 0; i < bits; i++)
        {
            int byteIndex = i / 8;
            int mask = 0x80 >> (i % 8);
            int prefixBit = byteIndex < prefix.Length ? prefix[byteIndex] & mask : 0;
            if ((address[byteIndex] & mask) != prefixBit) return false;
        }
        return true;
    }
}
