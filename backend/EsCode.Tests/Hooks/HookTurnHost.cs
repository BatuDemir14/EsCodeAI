using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Interfaces;
using EsCode.Application.Services.Rules;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.Hooks;

/// <summary>
/// A real agent host (temp database, data directory and workspace, scripted model) plus the hook files and the
/// Node helper scripts the turn-level hook tests need.
/// </summary>
public sealed class HookTurnHost : IDisposable
{
    public HookTurnHost(FuncLlm llm)
    {
        Llm = llm;
        Host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        DataRoot = Host.Get<IAppDataPaths>().DataRoot;
        Scripts = Path.Combine(DataRoot, "scripts");
        Recorder = HookTestSupport.WriteScript(Scripts, "rec.js", HookTestSupport.RecorderScript);
        Sleeper = HookTestSupport.WriteScript(Scripts, "sleep.js", HookTestSupport.SleeperScript);
    }

    public AgentTestHost Host { get; }
    public FuncLlm Llm { get; }
    public string DataRoot { get; }
    public string Scripts { get; }
    public string Recorder { get; }
    public string Sleeper { get; }
    public string Workspace => Host.Workspace;
    public string RealWorkspace => WorkspacePathGuard.ResolveRealPath(Host.Workspace)!;

    public string Out(string name) => Path.Combine(DataRoot, name + ".jsonl");

    /// <summary>A recorder hook: appends its run to <paramref name="outFile"/>, writes the messages, exits with <paramref name="exitCode"/>.</summary>
    public JsonObject RecorderHook(string outFile, int exitCode = 0, string? stderr = null, string? stdout = null, string? matcher = null) =>
        HookTestSupport.NodeHook(Recorder, [outFile, exitCode.ToString(), stderr ?? string.Empty, stdout ?? string.Empty], matcher);

    public void UserHooks(params (string Event, JsonObject Hook)[] hooks) =>
        File.WriteAllText(Path.Combine(DataRoot, "hooks.json"), HookTestSupport.HooksFile(hooks));

    public void WorkspaceHooks(params (string Event, JsonObject Hook)[] hooks) =>
        Host.WriteFile(".escode/hooks.json", HookTestSupport.HooksFile(hooks));

    /// <summary>Approves the workspace hook file as the settings dialog would: with the fingerprint it was shown.</summary>
    public void ApproveWorkspaceHooks()
    {
        var catalog = Host.Get<IHookCatalogService>();
        var file = catalog.Load([Workspace]).Files.Single(f => f.RootPath is not null);
        Assert.True(catalog.Approve(Workspace, file.Fingerprint));
    }

    public Task<TurnRun> RunAsync(string modeId = "agent", string prompt = "Do the task", string? sessionId = null) =>
        Host.RunTurnAsync(Llm, modeId, prompt, sessionId: sessionId);

    public static List<JsonElement> Runs(string outFile) => HookTestSupport.ReadRuns(outFile);

    public static string Env(JsonElement run, string name) =>
        run.GetProperty("env").TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    public static JsonElement Stdin(JsonElement run) => run.GetProperty("stdin");

    public static string Serialize(object value) => JsonSerializer.Serialize(value);

    public void Dispose() => Host.Dispose();
}
