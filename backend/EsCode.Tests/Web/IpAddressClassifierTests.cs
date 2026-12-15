using System.Net;
using EsCode.Infrastructure.Web;

namespace EsCode.Tests.Web;

public sealed class IpAddressClassifierTests
{
    [Theory]
    // IPv4: every refused range, with edge addresses.
    [InlineData("0.0.0.0", "this-network")]
    [InlineData("0.255.255.255", "this-network")]
    [InlineData("10.0.0.1", "private")]
    [InlineData("10.255.255.255", "private")]
    [InlineData("100.64.0.1", "carrier-grade NAT")]
    [InlineData("100.127.255.254", "carrier-grade NAT")]
    [InlineData("127.0.0.1", "loopback")]
    [InlineData("127.255.255.254", "loopback")]
    [InlineData("169.254.169.254", "link-local")]
    [InlineData("169.254.0.1", "link-local")]
    [InlineData("172.16.0.1", "private")]
    [InlineData("172.31.255.255", "private")]
    [InlineData("192.0.0.8", "IETF")]
    [InlineData("192.0.2.10", "documentation")]
    [InlineData("192.88.99.1", "6to4 relay")]
    [InlineData("192.168.1.1", "private")]
    [InlineData("198.18.0.1", "benchmarking")]
    [InlineData("198.19.255.255", "benchmarking")]
    [InlineData("198.51.100.7", "documentation")]
    [InlineData("203.0.113.9", "documentation")]
    [InlineData("224.0.0.1", "multicast")]
    [InlineData("239.255.255.250", "multicast")]
    [InlineData("240.0.0.1", "reserved")]
    [InlineData("255.255.255.255", "reserved")]
    // IPv6: every refused range.
    [InlineData("::", "unspecified")]
    [InlineData("::1", "loopback")]
    [InlineData("fe80::1", "link-local")]
    [InlineData("febf:ffff::1", "link-local")]
    [InlineData("fec0::1", "site-local")]
    [InlineData("fc00::1", "unique-local")]
    [InlineData("fd12:3456:789a::1", "unique-local")]
    [InlineData("ff02::1", "multicast")]
    [InlineData("ff05::2", "multicast")]
    [InlineData("100::1", "discard")]
    [InlineData("2001:db8::1", "documentation")]
    [InlineData("2001::1", "Teredo")]
    [InlineData("3fff::1", "documentation")]
    [InlineData("64:ff9b:1::1", "local NAT64")]
    // IPv6 forms that carry a refused IPv4 address.
    [InlineData("::ffff:127.0.0.1", "loopback")]
    [InlineData("::ffff:169.254.169.254", "link-local")]
    [InlineData("::ffff:10.1.2.3", "private")]
    [InlineData("::ffff:7f00:1", "loopback")]
    [InlineData("::127.0.0.1", "loopback")]
    [InlineData("::8.8.8.8", "IPv4-compatible")]
    [InlineData("64:ff9b::a9fe:a9fe", "NAT64")]
    [InlineData("64:ff9b::192.168.0.1", "private")]
    [InlineData("2002:7f00:0001::1", "6to4")]
    [InlineData("2002:a9fe:a9fe::", "link-local")]
    public void BlockedAddresses_AreRefused_WithTheirRange(string address, string expectedReason)
    {
        var reason = IpAddressClassifier.GetBlockReason(IPAddress.Parse(address));

        Assert.NotNull(reason);
        Assert.Contains(expectedReason, reason, StringComparison.OrdinalIgnoreCase);
        Assert.False(IpAddressClassifier.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("93.184.215.14")]
    [InlineData("100.63.255.255")] // just below CGNAT
    [InlineData("100.128.0.0")] // just above CGNAT
    [InlineData("172.15.255.255")] // just below 172.16/12
    [InlineData("172.32.0.0")] // just above 172.16/12
    [InlineData("169.253.255.255")]
    [InlineData("192.169.0.1")]
    [InlineData("223.255.255.254")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2a00:1450:4001:80b::200e")]
    [InlineData("::ffff:8.8.8.8")] // IPv4-mapped public address
    [InlineData("64:ff9b::808:808")] // NAT64 of 8.8.8.8
    [InlineData("2002:0808:0808::1")] // 6to4 of 8.8.8.8
    public void PublicAddresses_AreAllowed(string address)
    {
        Assert.Null(IpAddressClassifier.GetBlockReason(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("http://2130706433/")] // decimal 127.0.0.1
    [InlineData("http://0x7f000001/")] // hexadecimal
    [InlineData("http://017700000001/")] // octal
    [InlineData("http://0x7f.0.0.1/")] // mixed hexadecimal part
    [InlineData("http://0177.0.0.1/")] // octal part
    [InlineData("http://127.1/")] // short form
    [InlineData("http://127.0.1/")] // short form
    [InlineData("http://0/")] // 0.0.0.0
    [InlineData("http://2852039166/")] // decimal 169.254.169.254
    [InlineData("http://0xa9fea9fe/")] // hexadecimal 169.254.169.254
    [InlineData("http://[::ffff:127.0.0.1]/")]
    [InlineData("http://[::ffff:a9fe:a9fe]/")]
    [InlineData("http://[0:0:0:0:0:ffff:7f00:1]/")]
    [InlineData("http://[fe80::1%25eth0]/")]
    public async Task AlternativeSpellings_OfBlockedAddresses_AreRefused_WithoutAnyLookup(string url)
    {
        // A lookup would mean the spelling was not recognised as an address; the resolver then answers with a
        // blocked address anyway (like the OS resolver does for these spellings), so the URL is refused either way.
        var resolver = new FakeWebHostResolver((_, _) => [IPAddress.Loopback]);
        var guard = new WebAddressGuard(resolver, () => []);

        var (address, reason) = await guard.ResolveAsync(new Uri(url), CancellationToken.None);

        Assert.Null(address);
        Assert.Contains("blocked address", reason);
        Assert.Empty(resolver.Lookups);
    }

    [Fact]
    public async Task OwnInterfaceAddress_IsRefused_EvenWhenPublic()
    {
        var own = IPAddress.Parse("203.0.114.20");
        var guard = new WebAddressGuard(new FakeWebHostResolver((_, _) => [own]), () => [own]);

        var (address, reason) = await guard.ResolveAsync(new Uri("http://myself.example/"), CancellationToken.None);

        Assert.Null(address);
        Assert.Contains("address of this machine", reason);
        Assert.Null(guard.CheckAddress(IPAddress.Parse("203.0.114.21")));
    }

    [Fact]
    public async Task HostResolvingToAnyBlockedAddress_IsRefused_EvenIfAnotherAddressIsPublic()
    {
        var guard = new WebAddressGuard(
            new FakeWebHostResolver((_, _) => [IPAddress.Parse("93.184.215.14"), IPAddress.Parse("10.0.0.5")]),
            () => []);

        var (address, reason) = await guard.ResolveAsync(new Uri("https://mixed.example/"), CancellationToken.None);

        Assert.Null(address);
        Assert.Contains("private", reason);
    }
}
