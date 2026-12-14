using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using EsCode.Api.Infrastructure;

namespace EsCode.Tests.Api;

/// <summary>
/// Launchers prove that a backend holds their token without sending it (issue #19 security review): the health
/// endpoint answers a challenge with HMAC-SHA256(SHA-256(token), "challenge:localPort").
/// </summary>
public sealed class HealthProofTests : IClassFixture<EsCodeApiFactory>
{
    private const string Challenge = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";

    private readonly EsCodeApiFactory _factory;

    public HealthProofTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    private static string ExpectedProof(string token, string challenge, int port)
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{challenge}:{port}")));
    }

    [Fact]
    public void Proof_IsTheHmacOfTheChallengeAndPort_KeyedWithTheTokenHash()
    {
        var token = new ApiSessionToken(EsCodeApiFactory.TestToken);

        Assert.Equal(ExpectedProof(EsCodeApiFactory.TestToken, Challenge, 5188), token.ProofFor(Challenge, 5188));
        Assert.NotEqual(token.ProofFor(Challenge, 5188), token.ProofFor(Challenge, 5189));
        Assert.NotEqual(
            token.ProofFor(Challenge, 5188),
            new ApiSessionToken("another-session-token-0123456789abcdef0123456789").ProofFor(Challenge, 5188));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zz112233445566778899aabbccddeeff")]
    public void InvalidChallenge_GetsNoProof(string? challenge)
        => Assert.Null(new ApiSessionToken(EsCodeApiFactory.TestToken).ProofFor(challenge, 5188));

    [Fact]
    public async Task Health_AnswersAChallenge_WithoutTheClientSendingTheToken()
    {
        using var anonymous = _factory.CreateAnonymousClient();

        var body = await anonymous.GetFromJsonAsync<Health>($"/api/health?challenge={Challenge}");

        Assert.NotNull(body);
        Assert.False(body.Authorized);
        Assert.Equal(ExpectedProof(EsCodeApiFactory.TestToken, Challenge, 0), body.Proof);
    }

    [Fact]
    public async Task Health_WithoutChallenge_HasNoProof()
    {
        using var anonymous = _factory.CreateAnonymousClient();

        var body = await anonymous.GetFromJsonAsync<Health>("/api/health");

        Assert.NotNull(body);
        Assert.Null(body.Proof);
    }

    private sealed record Health(string Status, bool Authorized, string? Proof);
}
