using System.Runtime.CompilerServices;
using System.Text.Json;
using EsCode.Application.Services.Completion;

namespace EsCode.Tests.Completion;

public sealed class InlineCompletionPathPolicyTests
{
    /// <summary>Same file the desktop's rules.test.ts reads: client and server must give identical verdicts.</summary>
    private static JsonElement SharedCases([CallerFilePath] string thisFile = "") =>
        JsonElement.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(thisFile)!, "inline-completion-path-cases.json")));

    public static TheoryData<string> BlockedCases() => Read("blocked");

    public static TheoryData<string> AllowedCases() => Read("allowed");

    private static TheoryData<string> Read(string property)
    {
        var data = new TheoryData<string>();
        foreach (var item in SharedCases().GetProperty(property).EnumerateArray()) data.Add(item.GetString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(BlockedCases))]
    public void SharedTable_Blocked(string path) => Assert.True(InlineCompletionPathPolicy.IsBlocked(path), path);

    [Theory]
    [MemberData(nameof(AllowedCases))]
    public void SharedTable_Allowed(string path) => Assert.False(InlineCompletionPathPolicy.IsBlocked(path), path);

    [Theory]
    [InlineData("x:.env")]
    [InlineData(".env:stream")]
    [InlineData("foo/.env:x")]
    [InlineData("api:.env")]
    [InlineData("api:config/.env.production")]
    [InlineData("C:\\proj\\.env")]
    [InlineData("C:/proj/id_rsa")]
    [InlineData("docs:.ssh/config")]
    public void ColonsAnywhere_CannotHideASecret(string path) => Assert.True(InlineCompletionPathPolicy.IsBlocked(path));

    [Fact]
    public void RootPrefixedSourceFile_IsAllowed() => Assert.False(InlineCompletionPathPolicy.IsBlocked("api:src/app.ts"));

    [Fact]
    public void FoldersIgnoredInTheSettings_AreBlocked()
    {
        Assert.True(InlineCompletionPathPolicy.IsBlocked("generated/api.ts", ["generated"]));
        Assert.True(InlineCompletionPathPolicy.IsBlocked("api:generated/api.ts", ["generated"]));
        Assert.False(InlineCompletionPathPolicy.IsBlocked("src/generated.ts", ["generated"]));
    }

    [Fact]
    public void NulCharacter_MeansBinary()
    {
        Assert.True(InlineCompletionPathPolicy.LooksBinary("PK\0\u0003"));
        Assert.False(InlineCompletionPathPolicy.LooksBinary("plain text"));
    }
}
