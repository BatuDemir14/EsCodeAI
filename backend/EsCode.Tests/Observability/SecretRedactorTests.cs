using EsCode.Application.Services.Observability;

namespace EsCode.Tests.Observability;

/// <summary>The redaction table of session exports (issue #59): no fake secret of any kind survives.</summary>
public sealed class SecretRedactorTests
{
    private const string AppToken = "FAKE-APP-TOKEN-0000000000000000000000000000000000000000";
    private const string KnownKey = "my-custom-provider-key-123456";

    private static readonly string Home = Path.Combine(Path.GetTempPath(), "fakehome-user");

    private static SecretRedactor Redactor() => new([KnownKey], c => c == AppToken, Home);

    /// <summary>(case, text with the secret, the secret that must disappear).</summary>
    public static TheoryData<string, string, string> Table => new()
    {
        { "anthropic key", "key is sk-ant-api03-FAKEFAKEFAKEFAKEFAKEFAKEFAKE0000", "sk-ant-api03-FAKEFAKEFAKEFAKEFAKEFAKEFAKE0000" },
        { "openai key", "OPENAI: sk-proj-FAKEFAKEFAKEFAKEFAKEFAKE00", "sk-proj-FAKEFAKEFAKEFAKEFAKEFAKE00" },
        { "openai legacy key", "use sk-FAKEFAKEFAKEFAKEFAKE0000 now", "sk-FAKEFAKEFAKEFAKEFAKE0000" },
        { "google key", "https://generativelanguage.googleapis.com/v1?key=AIzaFAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE123", "AIzaFAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE123" },
        { "groq key", "gsk_FAKEFAKEFAKEFAKEFAKEFAKE0000", "gsk_FAKEFAKEFAKEFAKEFAKEFAKE0000" },
        { "github token", "token ghp_FAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE0000", "ghp_FAKEFAKEFAKEFAKEFAKEFAKEFAKEFAKE0000" },
        { "aws key", "AKIAIOSFODNN7EXAMPLE was leaked", "AKIAIOSFODNN7EXAMPLE" },
        { "jwt", "eyJGQUtFLUhFQURFUg.eyJGQUtFLVBBWUxPQUQ.FAKE-SIGNATURE-FAKE", "eyJGQUtFLVBBWUxPQUQ" },
        { "bearer header", "Authorization: Bearer FAKE.bearer-FAKE_000000", "FAKE.bearer-FAKE_000000" },
        { "app token", $"curl -H 'x: {AppToken}' http://127.0.0.1", AppToken },
        { "known stored key", $"configured with {KnownKey}.", KnownKey },
        { "connection string Password=", "Server=db;User Id=sa;Password=Hunter2Secret!;Encrypt=true", "Hunter2Secret!" },
        { "connection string pwd=", "Driver={x};Uid=app;Pwd=pa55word9;", "pa55word9" },
        { "postgres url", "postgres://admin:SuperSecretPw@db.example.test:5432/app", "SuperSecretPw" },
        { "json password", "{\"user\":\"a\",\"password\":\"Tr0ub4dor&3\"}", "Tr0ub4dor&3" },
        { "env style api key", "export STRIPE_API_KEY=rk_live_abcdef123456", "rk_live_abcdef123456" },
        { "dotenv block", "DB_HOST=localhost\nDB_PASS=letmein-42\nFEATURE=on", "letmein-42" },
        { "client secret yaml", "client_secret: s3cr3t-v4lue-xyz", "s3cr3t-v4lue-xyz" },
        { "private key", "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEAuniquekeymaterial\n-----END RSA PRIVATE KEY-----", "MIIEowIBAAKCAQEAuniquekeymaterial" },
        { "stripe secret key", "STRIPE=sk_live_FAKE00000000 set", "sk_live_FAKE00000000" },
        { "stripe restricted key", "using rk_live_FAKE11111111", "rk_live_FAKE11111111" },
        { "stripe publishable key", "pk_live_FAKE22222222 in page", "pk_live_FAKE22222222" },
        { "slack token", "slack xoxb-FAKE-FAKE-0000 bot", "xoxb-FAKE-FAKE-0000" },
        { "aws temporary key", "id ASIAFAKEFAKEFAKEFAKE here", "ASIAFAKEFAKEFAKEFAKE" },
        { "high entropy token near a secret word", "the api credential is 9f8e7d6c5b4a39281706f5e4d3c2b1a0FAKEq ok", "9f8e7d6c5b4a39281706f5e4d3c2b1a0FAKEq" },
        { "high entropy bearer value", "use bearer: aB3dE5gH7jK9mN1pQ3sT5vX7zA9cE1gI3kM5 now", "aB3dE5gH7jK9mN1pQ3sT5vX7zA9cE1gI3kM5" },
        { "home path", $"opened {Path.Combine(Home, "project", "a.cs")}", Home }
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Secret_DoesNotSurviveRedaction(string name, string text, string secret)
    {
        var redacted = Redactor().Redact(text);

        Assert.False(redacted.Contains(secret, StringComparison.Ordinal), $"{name}: '{secret}' is still in '{redacted}'");
    }

    [Theory]
    [InlineData("promptTokens: 1200, max_tokens = 4096, \"hasApiKey\": true")]
    [InlineData("Read src/app.ts (120 lines); tests passed.")]
    [InlineData("const total = items.length;")]
    [InlineData("the key insight: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void OrdinaryText_IsLeftAlone(string text)
    {
        Assert.Equal(text, Redactor().Redact(text));
    }

    [Fact]
    public void HomeDirectory_BecomesTilde()
    {
        Assert.Equal($"~{Path.DirectorySeparatorChar}src", Redactor().Redact(Path.Combine(Home, "src")));
    }

    [Theory]
    [InlineData(".env", true)]
    [InlineData("app/.env.local", true)]
    [InlineData("web:config\\prod.env", true)]
    [InlineData("C:/Repo/.ENV", true)]
    [InlineData("deploy/Prod.Env", true)]
    [InlineData("app.local.env", true)]
    [InlineData("src/environment.ts", false)]
    [InlineData("docs/env.md", false)]
    public void EnvFilePaths_AreRecognised(string path, bool expected)
    {
        Assert.Equal(expected, SecretRedactor.IsEnvFilePath(path));
    }

    [Theory]
    [InlineData("cat config/.ENV")]
    [InlineData("type deploy\\Prod.Env")]
    [InlineData("grep -n KEY app.local.env")]
    [InlineData("ls secrets/.env/ -la")]
    [InlineData("backend/.env.production:7:DB_PASS=x")]
    public void EnvFileReferences_AreFound_WhateverTheCaseOrShape(string text)
    {
        Assert.True(SecretRedactor.ReferencesEnvFile(text), text);
    }

    [Theory]
    [InlineData("{\"path\":\"src/.ENV\"}", true)]
    [InlineData("{\"files\":[{\"path\":\"a.ts\"},{\"path\":\"deploy/prod.env\"}]}", true)]
    [InlineData("{\"command\":\"cat app.local.env\"}", true)]
    [InlineData("{\"path\":\"src/app.ts\"", true)]
    [InlineData("{\"path\":\"src/environment.ts\",\"content\":\"process.env.PORT\"}", false)]
    public void ToolArguments_AreCheckedValueByValue_AndFailClosedWhenNotJson(string argumentsJson, bool expected)
    {
        Assert.Equal(expected, SecretRedactor.ArgumentsTouchEnvFile(argumentsJson));
    }
}
