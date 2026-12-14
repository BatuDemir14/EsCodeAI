using EsCode.Application.Services.Completion;

namespace EsCode.Tests.Completion;

public sealed class InlineCompletionPathPolicyTests
{
    [Theory]
    [InlineData(".env")]
    [InlineData("app/.env.production")]
    [InlineData("deploy/server.key")]
    [InlineData("certs/site.pem")]
    [InlineData("home/.ssh/id_rsa")]
    [InlineData("id_ed25519.pub")]
    [InlineData(".npmrc")]
    [InlineData("config/secrets.json")]
    [InlineData("aws/credentials")]
    [InlineData("node_modules/lib/index.js")]
    [InlineData("src\\bin\\Debug\\gen.cs")]
    [InlineData("api:.env")]
    [InlineData("mobile:certs/app.p12")]
    [InlineData("api:node_modules/x.js")]
    [InlineData("")]
    [InlineData("   ")]
    public void SecretIgnoredOrEmptyPaths_AreBlocked(string path)
        => Assert.True(InlineCompletionPathPolicy.IsBlocked(path));

    [Theory]
    [InlineData("src/app.ts")]
    [InlineData("backend/Program.cs")]
    [InlineData("docs/environment.md")]
    [InlineData("keyboard.py")]
    [InlineData("api:src/env.ts")]
    public void OrdinarySourceFiles_AreAllowed(string path)
        => Assert.False(InlineCompletionPathPolicy.IsBlocked(path));

    [Fact]
    public void FoldersIgnoredInTheSettings_AreBlocked()
    {
        Assert.True(InlineCompletionPathPolicy.IsBlocked("generated/api.ts", ["generated"]));
        Assert.False(InlineCompletionPathPolicy.IsBlocked("src/generated.ts", ["generated"]));
    }

    [Fact]
    public void NulCharacter_MeansBinary()
    {
        Assert.True(InlineCompletionPathPolicy.LooksBinary("PK\0\u0003"));
        Assert.False(InlineCompletionPathPolicy.LooksBinary("plain text"));
    }
}
