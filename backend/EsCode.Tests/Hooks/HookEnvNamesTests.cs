using EsCode.Application.Services.Hooks;

namespace EsCode.Tests.Hooks;

/// <summary>
/// Environment variables a hook definition may set. Project hooks get a true allowlist (shape + suffix, minus
/// loader and toolchain families); the user's own hooks only need a well-formed name.
/// </summary>
public sealed class HookEnvNamesTests
{
    public static TheoryData<string> AcceptedPerSuffix => new(
        HookEnvNames.AllowedWorkspaceSuffixes.Select(s => "MYSERVICE" + s));

    public static TheoryData<string> RefusedPerFamily => new(
        HookEnvNames.RefusedWorkspacePrefixes
            .Where(p => !p.StartsWith('_')) // "_JAVA_…" cannot pass the name shape anyway; checked below
            .Select(p => (p.EndsWith('_') ? p : p + "_") + "X_TOKEN"));

    [Theory]
    [MemberData(nameof(AcceptedPerSuffix))]
    public void WorkspaceHook_AcceptsEachAllowedSuffix(string name) =>
        Assert.Null(HookEnvNames.Validate(name, "value", isWorkspaceHook: true));

    [Theory]
    [MemberData(nameof(RefusedPerFamily))]
    public void WorkspaceHook_RefusesEachLoaderAndToolchainFamily(string name) =>
        Assert.NotNull(HookEnvNames.Validate(name, "value", isWorkspaceHook: true));

    [Theory]
    [InlineData("NODE_TOKEN")]
    [InlineData("GIT_API_KEY")]
    [InlineData("LD_PRELOAD")]
    [InlineData("DYLD_INSERT_LIBRARIES")]
    [InlineData("NODE_OPTIONS")]
    [InlineData("PYTHONPATH")]
    [InlineData("GOFLAGS")]
    [InlineData("GOPROXY")]
    [InlineData("CGO_CFLAGS")]
    [InlineData("CARGO_HOME")]
    [InlineData("RUSTC_WRAPPER")]
    [InlineData("BASH_FUNC_x%%")]
    [InlineData("_JAVA_OPTIONS")]
    [InlineData("PATH")]
    [InlineData("HOME")]
    [InlineData("TMPDIR")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("SSL_CERT_FILE")]
    [InlineData("BASH_ENV")]
    [InlineData("ZDOTDIR")]
    [InlineData("ESCODE_FILE_PATH")]
    [InlineData("lower_TOKEN")]
    [InlineData("MYSERVICE_FLAGS")]
    public void WorkspaceHook_RefusesNamesOutsideTheAllowlist(string name) =>
        Assert.NotNull(HookEnvNames.Validate(name, "value", isWorkspaceHook: true));

    /// <summary>Go's own variables never end in an allowed suffix, so no "GO" prefix rule is needed (it refused names such as GOOGLE_API_KEY).</summary>
    [Theory]
    [InlineData("GOOGLE_API_KEY")]
    [InlineData("GOOGLE_PROJECT")]
    [InlineData("GOTENBERG_URL")]
    public void WorkspaceHook_AcceptsServiceNamesThatMerelyStartWithGo(string name) =>
        Assert.Null(HookEnvNames.Validate(name, "value", isWorkspaceHook: true));

    [Fact]
    public void ARefusalByShape_ExplainsTheAcceptedSuffixes()
    {
        var message = HookEnvNames.Validate("MYSERVICE_FLAGS", "x", isWorkspaceHook: true);
        Assert.Contains("_TOKEN", message);
        Assert.Contains("_MODEL", message);
    }

    [Theory]
    [InlineData("NODE_OPTIONS")]
    [InlineData("PATH")]
    [InlineData("my_var")]
    public void UserHook_MaySetAnyWellFormedName(string name) =>
        Assert.Null(HookEnvNames.Validate(name, "value", isWorkspaceHook: false));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NeitherSource_MaySetEscodeVariables_OrMultiLineOrHugeValues(bool workspace)
    {
        Assert.NotNull(HookEnvNames.Validate("ESCODE_API_TOKEN", "x", workspace));
        Assert.NotNull(HookEnvNames.Validate("A_TOKEN", "line1\nline2", workspace));
        Assert.NotNull(HookEnvNames.Validate("A_TOKEN", "nul\0", workspace));
        Assert.NotNull(HookEnvNames.Validate("A_TOKEN", new string('x', HookEnvNames.MaxValueChars + 1), workspace));
        Assert.Null(HookEnvNames.Validate("A_TOKEN", new string('x', HookEnvNames.MaxValueChars), workspace));
    }
}
