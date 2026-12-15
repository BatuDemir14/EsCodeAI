using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;

namespace EsCode.Tests.Customization;

/// <summary>Single-entry edits of a hooks.json text: validated like a loaded file, everything else kept.</summary>
public sealed class HookFileEditorTests
{
    private const string Root = "/work/app";

    private static List<HookDefinition> Load(string text, string source = HookSources.Workspace) =>
        HookConfigParser.Parse(text, source, Root, "hooks.json").Hooks;

    [Fact]
    public void Upsert_IntoNoFile_CreatesAValidFile()
    {
        var result = HookFileEditor.Upsert(null, new HookEntryInput("PostToolUse", "write_file", "npx prettier --write $ESCODE_FILE_PATH", TimeoutSeconds: 20),
            null, HookSources.Workspace, Root, ".escode/hooks.json");

        Assert.True(result.Ok, result.Error);
        var hook = Assert.Single(Load(result.Text!));
        Assert.Equal(result.Hook!.Key, hook.Key);
        Assert.Equal("write_file", hook.Matcher);
        Assert.Equal(20, hook.TimeoutSeconds);
        Assert.DoesNotContain("\r", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Upsert_KeepsOtherEntriesAndUnknownKeys_AndReplaceKeepsThePosition()
    {
        const string text = """
            // comment
            { "hooks": { "Stop": [ { "command": "node a.js" }, { "command": "node b.js" } ] }, "note": "keep" }
            """;
        var first = Load(text)[0];

        var result = HookFileEditor.Upsert(text, new HookEntryInput("Stop", null, "node c.js"), first.Key, HookSources.Workspace, Root, "f");

        Assert.True(result.Ok, result.Error);
        var hooks = Load(result.Text!);
        Assert.Equal(["node c.js", "node b.js"], hooks.Select(h => h.Command));
        Assert.Equal("keep", JsonElement.Parse(result.Text!).GetProperty("note").GetString());
    }

    [Fact]
    public void Upsert_RefusesWhatTheLoaderWouldRefuse_AndDuplicates()
    {
        const string text = """{ "hooks": { "Stop": [ { "command": "node a.js" } ] } }""";

        Assert.False(HookFileEditor.Upsert(text, new HookEntryInput("Stop", null, "echo hi", Shell: true), null, HookSources.Workspace, Root, "f").Ok);
        Assert.False(HookFileEditor.Upsert(text, new HookEntryInput("Stop", null, "bash -c \"echo hi\""), null, HookSources.Workspace, Root, "f").Ok);
        Assert.False(HookFileEditor.Upsert(text, new HookEntryInput("Never", null, "node x.js"), null, HookSources.Workspace, Root, "f").Ok);
        Assert.False(HookFileEditor.Upsert(text, new HookEntryInput("Stop", null, "node a.js"), null, HookSources.Workspace, Root, "f").Ok);
        Assert.False(HookFileEditor.Upsert("{ not json", new HookEntryInput("Stop", null, "node a.js"), null, HookSources.Workspace, Root, "f").Ok);
        // The user's own file may use the shell.
        Assert.True(HookFileEditor.Upsert(text, new HookEntryInput("Stop", null, "echo hi", Shell: true), null, HookSources.User, null, "f").Ok);
    }

    [Fact]
    public void Remove_DropsTheEntry_AndAnEmptyEvent()
    {
        const string text = """{ "hooks": { "Stop": [ { "command": "node a.js" } ], "PreToolUse": [ { "command": "node b.js" } ] } }""";
        var stop = Load(text).Single(h => h.Event == "Stop");

        var result = HookFileEditor.Remove(text, stop.Key, HookSources.Workspace, Root);

        Assert.True(result.Ok, result.Error);
        Assert.False(JsonElement.Parse(result.Text!).GetProperty("hooks").TryGetProperty("Stop", out _));
        Assert.Single(Load(result.Text!));
        Assert.False(HookFileEditor.Remove(text, "missing", HookSources.Workspace, Root).Ok);
    }
}
