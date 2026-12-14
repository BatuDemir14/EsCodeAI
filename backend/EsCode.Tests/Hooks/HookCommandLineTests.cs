using System.Collections;
using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;

namespace EsCode.Tests.Hooks;

/// <summary>Splitting a configured command into an argument array and building the hook environment.</summary>
public sealed class HookCommandLineTests
{
    [Fact]
    public void Split_GroupsQuotedWords_AndRemovesTheQuotes()
    {
        Assert.True(HookCommandLine.TrySplit("npx prettier --write \"$ESCODE_FILE_PATH\" 'a b'", out var words));
        Assert.Equal(["npx", "prettier", "--write", "$ESCODE_FILE_PATH", "a b"], words);
    }

    [Fact]
    public void Substitute_KeepsAValueWithShellMetacharacters_AsOneLiteralArgument()
    {
        var values = new Dictionary<string, string> { ["ESCODE_FILE_PATH"] = "/ws/a b; rm -rf ~ $(touch x) `id`.ts" };

        Assert.Equal("/ws/a b; rm -rf ~ $(touch x) `id`.ts", HookCommandLine.Substitute("$ESCODE_FILE_PATH", values));
        Assert.Equal("--file=/ws/a b; rm -rf ~ $(touch x) `id`.ts", HookCommandLine.Substitute("--file=${ESCODE_FILE_PATH}", values));
        Assert.Equal("$HOME", HookCommandLine.Substitute("$HOME", values));
    }

    private static HookDefinition Hook(string source, Dictionary<string, string>? env = null) => new(
        HookEvents.Stop, null, "node", null, false, null, env ?? new Dictionary<string, string>(), 30, source,
        source == HookSources.Workspace ? "/ws" : null, "k");

    private static IDictionary Parent() => new Hashtable
    {
        ["PATH"] = "/usr/bin",
        ["HOME"] = "/home/u",
        ["ESCODE_API_TOKEN"] = "canary-token",
        ["ESCODE_DATA_DIR"] = "/data",
        ["OPENAI_API_KEY"] = "sk-canary",
        ["ANTHROPIC_API_KEY"] = "sk-ant-canary",
        ["GITHUB_TOKEN"] = "ghp-canary",
        ["AWS_SECRET_ACCESS_KEY"] = "aws-canary",
        ["DB_PASSWORD"] = "pw-canary",
        ["SOME_SERVICE_KEY"] = "key-canary",
        ["EDITOR"] = "vim",
        ["NODE_OPTIONS"] = "--inspect"
    };

    private static readonly Dictionary<string, string> EventValues = new()
    {
        ["ESCODE_FILE_PATH"] = "/ws/a.ts",
        ["ESCODE_TOOL_NAME"] = "write_file",
        ["ESCODE_WORKSPACE"] = "/ws"
    };

    [Fact]
    public void UserHookEnvironment_DropsSecretsAndEscodeVariables_KeepsTheRest()
    {
        var env = HookEnvironment.Build(Hook(HookSources.User), Parent(), EventValues);

        Assert.DoesNotContain(env.Values, v => v.Contains("canary", StringComparison.Ordinal));
        Assert.False(env.ContainsKey("ESCODE_DATA_DIR"));
        Assert.Equal("vim", env["EDITOR"]);
        Assert.Equal("/usr/bin", env["PATH"]);
        Assert.Equal("/ws/a.ts", env["ESCODE_FILE_PATH"]);
        Assert.Equal("write_file", env["ESCODE_TOOL_NAME"]);
        Assert.Equal("/ws", env["ESCODE_WORKSPACE"]);
    }

    [Fact]
    public void WorkspaceHookEnvironment_KeepsOnlyThePassThroughNames_PlusItsAllowedOwn()
    {
        var env = HookEnvironment.Build(
            Hook(HookSources.Workspace, new Dictionary<string, string> { ["LINT_LEVEL"] = "warn", ["NODE_OPTIONS"] = "--require evil" }),
            Parent(),
            EventValues);

        Assert.Equal(["ESCODE_FILE_PATH", "ESCODE_TOOL_NAME", "ESCODE_WORKSPACE", "HOME", "LINT_LEVEL", "PATH"],
            env.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void EventValues_CannotBeReplacedByTheDefinition()
    {
        var env = HookEnvironment.Build(
            Hook(HookSources.User, new Dictionary<string, string> { ["ESCODE_FILE_PATH"] = "/etc/passwd" }),
            Parent(),
            EventValues);

        Assert.Equal("/ws/a.ts", env["ESCODE_FILE_PATH"]);
    }
}
