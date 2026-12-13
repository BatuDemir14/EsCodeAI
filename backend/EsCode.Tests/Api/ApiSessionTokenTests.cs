using EsCode.Api.Infrastructure;

namespace EsCode.Tests.Api;

[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ApiSessionTokenTests
{
    private const string Token = "unit-test-token-0123456789abcdef0123456789abcdef";

    [Fact]
    public void Matches_OnlyTheExactToken()
    {
        var token = new ApiSessionToken(Token);

        Assert.True(token.Matches(Token));
        Assert.False(token.Matches(null));
        Assert.False(token.Matches(string.Empty));
        Assert.False(token.Matches(Token + "x"));
        Assert.False(token.Matches(Token[..^1]));
        Assert.False(token.Matches(Token.ToUpperInvariant()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short-token")]
    public void WeakToken_IsRefused_AndTheMessageDoesNotEchoIt(string weak)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new ApiSessionToken(weak));

        Assert.Contains(ApiSessionToken.EnvironmentVariable, ex.Message);
        if (weak.Trim().Length > 0) Assert.DoesNotContain(weak.Trim(), ex.Message);
    }

    [Fact]
    public void FromEnvironment_UsesSuppliedToken_AndRemovesItFromTheProcessEnvironment()
    {
        Environment.SetEnvironmentVariable(ApiSessionToken.EnvironmentVariable, Token);
        try
        {
            var token = ApiSessionToken.FromEnvironment();

            Assert.True(token.WasSupplied);
            Assert.True(token.Matches(Token));
            Assert.Null(Environment.GetEnvironmentVariable(ApiSessionToken.EnvironmentVariable));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ApiSessionToken.EnvironmentVariable, null);
        }
    }

    [Fact]
    public void FromEnvironment_WithoutToken_FailsClosedWithAnUnknownRandomToken()
    {
        Environment.SetEnvironmentVariable(ApiSessionToken.EnvironmentVariable, null);

        var first = ApiSessionToken.FromEnvironment();

        Assert.False(first.WasSupplied);
        Assert.False(first.Matches(string.Empty));
        Assert.False(first.Matches(Token));
    }

    [Theory]
    [InlineData(null, "http://127.0.0.1:5188")]
    [InlineData("", "http://127.0.0.1:5188")]
    [InlineData("http://127.0.0.1:6001", "http://127.0.0.1:6001")]
    [InlineData("http://localhost:6001;http://[::1]:6001", "http://localhost:6001;http://[::1]:6001")]
    public void LoopbackUrls_AreAccepted(string? configured, string expected)
        => Assert.Equal(expected.Split(';'), LoopbackEndpoints.Resolve(configured));

    [Theory]
    [InlineData("http://0.0.0.0:5188")]
    [InlineData("http://*:5188")]
    [InlineData("http://+:5188")]
    [InlineData("http://192.168.1.10:5188")]
    [InlineData("http://example.com:5188")]
    [InlineData("http://127.0.0.1:5188;http://0.0.0.0:5188")]
    [InlineData("https://127.0.0.1:5188")]
    [InlineData("not a url")]
    public void NonLoopbackUrls_AreRefused(string configured)
        => Assert.Throws<InvalidOperationException>(() => LoopbackEndpoints.Resolve(configured));
}
