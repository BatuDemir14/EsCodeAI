using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;

namespace EsCode.Tests.Hooks;

/// <summary>Parsing and validation of <c>hooks.json</c> (issue #16, "Birim: yapılandırma ayrıştırma").</summary>
public sealed class HookConfigParserTests
{
    private static (List<HookDefinition> Hooks, List<HookProblem> Problems) User(string json) =>
        HookConfigParser.Parse(json, HookSources.User, null, "hooks.json");

    private static (List<HookDefinition> Hooks, List<HookProblem> Problems) Workspace(string json) =>
        HookConfigParser.Parse(json, HookSources.Workspace, "/repo", ".escode/hooks.json");

    [Fact]
    public void TheIssueExample_Parses_WithItsMatcherCommandAndTimeout()
    {
        var (hooks, problems) = User("""
            { "hooks": { "PostToolUse": [ { "matcher": "write_file|edit_file|batch_write_files", "command": "npx prettier --write \"$ESCODE_FILE_PATH\"", "timeoutSeconds": 30 } ] } }
            """);

        Assert.Empty(problems);
        var hook = Assert.Single(hooks);
        Assert.Equal(HookEvents.PostToolUse, hook.Event);
        Assert.Equal("write_file|edit_file|batch_write_files", hook.Matcher);
        Assert.Equal("npx prettier --write \"$ESCODE_FILE_PATH\"", hook.Command);
        Assert.Equal(30, hook.TimeoutSeconds);
        Assert.False(hook.Shell);
        Assert.Equal(HookSources.User, hook.Source);
    }

    [Fact]
    public void AllFourEvents_AreAccepted_AndTheTimeoutDefaultsTo30Seconds()
    {
        var (hooks, problems) = User("""
            { "hooks": {
              "PreToolUse": [ { "command": "a" } ],
              "PostToolUse": [ { "command": "b" } ],
              "UserPromptSubmit": [ { "command": "c" } ],
              "Stop": [ { "command": "d" } ]
            } }
            """);

        Assert.Empty(problems);
        Assert.Equal(HookEvents.All, hooks.Select(h => h.Event));
        Assert.All(hooks, h => Assert.Equal(30, h.TimeoutSeconds));
        Assert.All(hooks, h => Assert.Null(h.Matcher));
    }

    [Theory]
    [InlineData("not json", "geçerli JSON")]
    [InlineData("{ \"other\": 1 }", "\"hooks\"")]
    [InlineData("{ \"hooks\": { \"BeforeAll\": [] } }", "Bilinmeyen olay")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { } ] } }", "\"command\" gerekli")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { \"command\": \"x\", \"timeoutSeconds\": 0 } ] } }", "timeoutSeconds")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { \"command\": \"x\", \"timeoutSeconds\": 601 } ] } }", "timeoutSeconds")]
    [InlineData("{ \"hooks\": { \"PreToolUse\": [ { \"command\": \"x\", \"matcher\": \"(\" } ] } }", "düzenli ifade")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { \"command\": \"x \\\"unclosed\" } ] } }", "tırnak")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { \"command\": \"x\", \"cwd\": \"/etc\" } ] } }", "cwd")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { \"command\": \"x\", \"args\": [ 1 ] } ] } }", "args")]
    [InlineData("{ \"hooks\": { \"Stop\": [ { \"command\": \"x\", \"command\": \"y\" } ] } }", "geçerli JSON")]
    public void InvalidInput_IsReported_AndNotLoaded(string json, string expectedProblem)
    {
        var (hooks, problems) = User(json);

        Assert.Empty(hooks);
        Assert.Contains(problems, p => p.Message.Contains(expectedProblem, StringComparison.Ordinal));
    }

    [Fact]
    public void OneBadEntry_DoesNotDropTheOthers()
    {
        var (hooks, problems) = User("""{ "hooks": { "Stop": [ { "command": "ok" }, { "matcher": 5 }, { "command": "also-ok" } ] } }""");

        Assert.Equal(["ok", "also-ok"], hooks.Select(h => h.Command));
        Assert.Contains(problems, p => p.Message.StartsWith("Stop #2", StringComparison.Ordinal));
    }

    [Fact]
    public void Shell_IsAllowedForUserHooks_ButNeverForWorkspaceHooks()
    {
        const string json = """{ "hooks": { "Stop": [ { "command": "echo $ESCODE_WORKSPACE", "shell": true } ] } }""";

        Assert.True(Assert.Single(User(json).Hooks).Shell);
        var (hooks, problems) = Workspace(json);
        Assert.Empty(hooks);
        Assert.Contains(problems, p => p.Message.Contains("kabuk", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sh -c 'rm -rf x'")]
    [InlineData("bash script.sh")]
    [InlineData("/bin/zsh -c x")]
    [InlineData("cmd.exe /c del x")]
    [InlineData("powershell -Command x")]
    [InlineData("pwsh.exe -c x")]
    [InlineData("tools\\build.cmd")]
    [InlineData("run.bat")]
    [InlineData("env FOO=1 node x")]
    public void WorkspaceHooks_CannotStartAShellByAnotherName(string command)
    {
        var json = $$"""{ "hooks": { "Stop": [ { "command": {{System.Text.Json.JsonSerializer.Serialize(command)}} } ] } }""";

        Assert.Empty(Workspace(json).Hooks);
        Assert.Single(User(json).Hooks);
    }

    [Fact]
    public void ArgsArray_MakesCommandTheProgram()
    {
        var (hooks, _) = Workspace("""{ "hooks": { "PostToolUse": [ { "command": "node", "args": ["fmt.js", "$ESCODE_FILE_PATH"], "cwd": "tools" } ] } }""");

        var hook = Assert.Single(hooks);
        Assert.Equal("node", hook.Command);
        Assert.Equal(["fmt.js", "$ESCODE_FILE_PATH"], hook.Args);
        Assert.Equal("tools", hook.Cwd);
        Assert.Equal("node fmt.js $ESCODE_FILE_PATH", hook.DisplayCommand);
    }

    [Fact]
    public void TheKey_IsStable_AndChangesWithAnyField()
    {
        const string a = """{ "hooks": { "Stop": [ { "command": "x", "timeoutSeconds": 5 } ] } }""";
        const string b = """{ "hooks": { "Stop": [ { "command": "x", "timeoutSeconds": 6 } ] } }""";

        Assert.Equal(User(a).Hooks[0].Key, User(a).Hooks[0].Key);
        Assert.NotEqual(User(a).Hooks[0].Key, User(b).Hooks[0].Key);
        Assert.NotEqual(User(a).Hooks[0].Key, Workspace(a).Hooks[0].Key);
    }

    [Fact]
    public void AtMost50HooksAreLoadedFromOneFile()
    {
        var entries = string.Join(",", Enumerable.Range(0, 60).Select(i => $$"""{ "command": "c{{i}}" }"""));
        var (hooks, problems) = User($$"""{ "hooks": { "Stop": [ {{entries}} ] } }""");

        Assert.Equal(HookConfigParser.MaxHooksPerFile, hooks.Count);
        Assert.Contains(problems, p => p.Message.Contains("en fazla", StringComparison.Ordinal));
    }

    [Fact]
    public void WorkspaceEnv_IsLimitedToTheAllowlist_UserEnvIsNot()
    {
        const string json = """{ "hooks": { "Stop": [ { "command": "x", "env": { "NODE_OPTIONS": "--require evil.js" } } ] } }""";

        Assert.Empty(Workspace(json).Hooks);
        Assert.Single(User(json).Hooks);
    }

    [Theory]
    [InlineData("command", "rm‮exe.txt")]
    [InlineData("command", "no​de")]
    [InlineData("args", "a⁦b")]
    [InlineData("args", "line1\nline2")]
    [InlineData("args", "﻿x")]
    [InlineData("args", "x؜y")]
    [InlineData("args", "x‎y")]
    [InlineData("cwd", "tools⁠")]
    [InlineData("matcher", "write_file‍")]
    [InlineData("env", "a‪b")]
    public void WorkspaceHooks_WithHiddenOrBidiCharacters_AreRefused(string field, string value)
    {
        var entry = new System.Text.Json.Nodes.JsonObject { ["command"] = "node", ["args"] = new System.Text.Json.Nodes.JsonArray("x.js") };
        switch (field)
        {
            case "args": entry["args"] = new System.Text.Json.Nodes.JsonArray("x.js", value); break;
            case "env": entry["env"] = new System.Text.Json.Nodes.JsonObject { ["LINT_LEVEL"] = value }; break;
            default: entry[field] = value; break;
        }
        var json = new System.Text.Json.Nodes.JsonObject
        {
            ["hooks"] = new System.Text.Json.Nodes.JsonObject { ["PreToolUse"] = new System.Text.Json.Nodes.JsonArray(entry) }
        }.ToJsonString();

        var (hooks, problems) = Workspace(json);

        Assert.Empty(hooks);
        Assert.NotEmpty(problems);
    }

    [Fact]
    public void ABidiCharacterInAWorkspaceCommand_IsRefusedWithAReason()
    {
        var (_, problems) = Workspace("{ \"hooks\": { \"Stop\": [ { \"command\": \"node\", \"args\": [\"a‮b.js\"] } ] } }");

        Assert.Contains(problems, p => p.Message.Contains("bidi", StringComparison.Ordinal));
    }
}
