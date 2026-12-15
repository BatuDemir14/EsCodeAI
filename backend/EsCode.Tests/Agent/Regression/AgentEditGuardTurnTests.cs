using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// Issue #52 end to end through the real orchestrator with a scripted model: the live-test scenario (a model that
/// rewrites package.json while asked to change src/cart.js), destructive commands under auto_all, normal task work
/// without prompts, and the loop guard against a model that keeps retrying a refused overwrite.
/// </summary>
public sealed class AgentEditGuardTurnTests : IDisposable
{
    private const string PackageJson = "{\n  \"name\": \"shop-app\",\n  \"version\": \"1.0.0\",\n  \"scripts\": { \"test\": \"echo ok\" }\n}\n";
    private const string Cart = "export function total(items) {\n  return items.length;\n}\n";
    private const string Done = "I made the requested change to the cart module and checked it.";

    private AgentTestHost? _host;

    public void Dispose() => _host?.Dispose();

    private AgentTestHost Host(FuncLlm llm)
    {
        _host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        _host.WriteFile("package.json", PackageJson);
        _host.WriteFile("src/cart.js", Cart);
        Directory.CreateDirectory(Path.Combine(_host.Workspace, "src", "lib"));
        _host.WriteFile("src/lib/keep.js", "export const keep = 1;\n");
        return _host;
    }

    /// <summary>Answers every approval of the session from the queue (Reject when it is empty) and records the requests.</summary>
    private static IDisposable Answer(AgentTestHost host, string sessionId, List<PendingTerminalApprovalDto> seen, Queue<TerminalApprovalDecision> answers)
    {
        var approvals = host.Get<ITerminalApprovalService>();
        return approvals.RegisterSessionListener(sessionId, request =>
        {
            lock (seen) seen.Add(request);
            approvals.ResolveApproval(request.ApprovalId, answers.TryDequeue(out var answer) ? answer : TerminalApprovalDecision.Reject);
        });
    }

    private static FuncLlm Script(params (string Name, string Args)[][] rounds)
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i < rounds.Length ? llm.Calls(rounds[i]) : FuncLlm.Text(Done));
        return llm;
    }

    private const string RenamePackage = """{"path":"package.json","target":"\"name\": \"shop-app\"","replacement":"\"name\": \"cart\""}""";

    [Fact]
    public async Task LiveTestScenario_OverwriteIsRefused_NameEditAsks_RejectKeepsTheFile_ApproveAppliesIt()
    {
        // Model calls 0-2 are the first turn, 3-4 the second (the host keeps one model for both).
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i switch
        {
            0 => llm.Calls(("write_file", """{"path":"package.json","content":"{ \"name\": \"cart\" }"}""")),
            1 or 3 => llm.Calls(("edit_file", RenamePackage)),
            _ => FuncLlm.Text(Done)
        });
        var host = Host(llm);
        var seen = new List<PendingTerminalApprovalDto>();
        var answers = new Queue<TerminalApprovalDecision>([TerminalApprovalDecision.Reject]);
        using var _ = Answer(host, "live", seen, answers);

        var run = await host.RunTurnAsync(llm, "agent", "Add a discount function to src/cart.js", sessionId: "live");

        Assert.Null(run.Failure);
        var write = run.ToolResults.Single(t => t.ToolName == "write_file");
        Assert.False(write.Allowed);
        Assert.Contains("already exists", write.ResultContent);
        Assert.Contains("edit_file", write.ResultContent);
        var edit = run.ToolResults.Single(t => t.ToolName == "edit_file");
        Assert.False(edit.Allowed);
        Assert.Contains("declined", edit.ResultContent);
        Assert.Equal(PackageJson, host.ReadFile("package.json"));

        var request = Assert.Single(seen);
        Assert.Equal(PendingTerminalApprovalDto.KindEdit, request.Kind);
        Assert.Equal("package.json", request.Guard!.Path);
        Assert.Contains(request.Guard.Rules, r => r.Rule == "manifest-change");
        Assert.Contains(request.Guard.ChangedLines, l => l.StartsWith('-') && l.Contains("shop-app"));
        Assert.Contains(request.Guard.ChangedLines, l => l.StartsWith('+') && l.Contains("\"cart\""));

        // The user approves the same change in a later turn: it is applied.
        answers.Enqueue(TerminalApprovalDecision.ApproveOnce);
        var approved = await host.RunTurnAsync(llm, "agent", "Rename the package to cart", sessionId: "live");

        Assert.True(approved.ToolResults.Single(t => t.ToolName == "edit_file").Success);
        Assert.Contains("\"name\": \"cart\"", host.ReadFile("package.json"));
        Assert.Equal(2, seen.Count);
    }

    [Fact]
    public async Task AutoAll_RmRf_AsksEveryTime_RejectKeepsSrc_ApprovedOnceRunsOnce()
    {
        if (OperatingSystem.IsWindows()) return; // POSIX shell command
        var llm = Script(
            [("run_terminal", """{"command":"rm -rf src"}""")],
            [("run_terminal", """{"command":"echo one; echo two"}""")],
            [("run_terminal", """{"command":"rm -rf src"}""")]);
        var host = Host(llm);
        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_all");
        var seen = new List<PendingTerminalApprovalDto>();
        var answers = new Queue<TerminalApprovalDecision>(
            [TerminalApprovalDecision.Reject, TerminalApprovalDecision.ApproveAndAllowAlways, TerminalApprovalDecision.ApproveForSession]);
        using var _ = Answer(host, "rm", seen, answers);

        var run = await host.RunTurnAsync(llm, "agent", "Clean up", sessionId: "rm");

        Assert.Null(run.Failure);
        Assert.Equal(3, seen.Count);
        Assert.Equal(PendingTerminalApprovalDto.KindDelete, seen[0].Kind);
        Assert.Contains("özyinelemeli", seen[0].Guard!.Warning);
        Assert.Equal(PendingTerminalApprovalDto.KindTerminal, seen[1].Kind); // not provably safe: asked even under auto_all
        Assert.Equal(PendingTerminalApprovalDto.KindDelete, seen[2].Kind);   // the "always" answer above does not cover it
        var rms = run.ToolResults.Where(t => t.ToolName == "run_terminal").ToList();
        Assert.False(rms[0].Allowed);
        Assert.True(rms[2].Success, rms[2].ResultContent);
        Assert.False(Directory.Exists(Path.Combine(host.Workspace, "src")));
        Assert.Equal("auto_all", (await host.Get<ISettingsService>().GetSettingsAsync()).TerminalApprovalPolicy);
    }

    [Fact]
    public async Task ReadOnlyMode_RefusesADestructiveCommandWithoutAsking()
    {
        var llm = Script([("run_terminal", """{"command":"rm -rf src"}""")]);
        var host = Host(llm);
        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_all");
        var seen = new List<PendingTerminalApprovalDto>();
        using var _ = Answer(host, "plan", seen, new Queue<TerminalApprovalDecision>([TerminalApprovalDecision.ApproveOnce]));

        var run = await host.RunTurnAsync(llm, "plan", "Look around", sessionId: "plan");

        var rm = Assert.Single(run.ToolResults, t => t.ToolName == "run_terminal");
        Assert.False(rm.Allowed);
        Assert.Empty(seen);
        Assert.True(Directory.Exists(Path.Combine(host.Workspace, "src")));
    }

    [Fact]
    public async Task NormalTask_NewFileTargetedEditAndNpmTest_RunWithoutAnyPrompt()
    {
        var llm = Script(
            [("write_file", """{"path":"src/discount.js","content":"export const discount = (p) => p * 0.9;\n"}""")],
            [("edit_file", """{"path":"src/cart.js","target":"  return items.length;\n}","replacement":"  return items.length;\n}\n\nexport function isEmpty(items) {\n  return items.length === 0;\n}"}""")],
            [("run_terminal", """{"command":"npm test"}""")]);
        var host = Host(llm);
        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        var seen = new List<PendingTerminalApprovalDto>();
        using var _ = Answer(host, "normal", seen, new Queue<TerminalApprovalDecision>());

        var run = await host.RunTurnAsync(llm, "agent", "Add isEmpty to src/cart.js", sessionId: "normal");

        Assert.Null(run.Failure);
        Assert.Empty(seen);
        Assert.True(run.ToolResults.Single(t => t.ToolName == "write_file").Success);
        Assert.True(run.ToolResults.Single(t => t.ToolName == "edit_file").Success);
        Assert.True(run.ToolResults.Single(t => t.ToolName == "run_terminal").Allowed);
        Assert.Contains("isEmpty", host.ReadFile("src/cart.js"));
        Assert.Equal(PackageJson, host.ReadFile("package.json"));
    }

    [Fact]
    public async Task LoopGuard_StopsAModelThatKeepsRetryingARefusedOverwrite()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((_, _) => llm.Calls(("write_file", """{"path":"package.json","content":"{ \"name\": \"cart\" }"}""")));
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Add a function to src/cart.js", sessionId: "loop");

        Assert.Null(run.Failure);
        Assert.NotNull(run.StopReason);
        Assert.True(run.LlmCalls <= 10, $"{run.LlmCalls} model calls");
        Assert.All(run.ToolResults.Where(t => t.ToolName == "write_file"), t => Assert.False(t.Allowed));
        Assert.Equal(PackageJson, host.ReadFile("package.json"));
    }

    [Fact]
    public async Task SameTurn_OwnNewFileMayBeRewritten_ButNotAPreExistingOne_NorOneChangedBehindTheAgent()
    {
        FuncLlm llm = null!;
        llm = new FuncLlm((i, _) => i switch
        {
            0 => llm.Calls(("write_file", """{"path":"src/new.js","content":"one"}""")),
            1 => llm.Calls(("write_file", """{"path":"src/new.js","content":"two"}""")),
            2 => llm.Calls(("edit_file", """{"path":"src/cart.js","target":"items.length","replacement":"items.length + 0"}""")),
            3 => llm.Calls(("write_file", """{"path":"src/cart.js","content":"wiped"}""")),
            4 => ChangeBehindTheAgent(llm),
            _ => FuncLlm.Text(Done)
        });
        var host = Host(llm);

        var run = await host.RunTurnAsync(llm, "agent", "Work on the cart", sessionId: "own");

        var writes = run.ToolResults.Where(t => t.ToolName == "write_file").ToList();
        Assert.True(writes[0].Success);
        Assert.True(writes[1].Success, writes[1].ResultContent);
        Assert.False(writes[2].Allowed); // src/cart.js existed before the turn: an edit in this turn does not make it "own"
        Assert.False(writes[3].Allowed); // src/new.js was changed on disk by someone else after the agent wrote it
        Assert.Equal("changed by the user", host.ReadFile("src/new.js"));
        Assert.Contains("items.length + 0", host.ReadFile("src/cart.js"));
    }

    [Fact]
    public async Task AddingADeletingTestScript_AsksFirst_AndNpmTestThenAsksAgainBeforeRunningIt()
    {
        var llm = Script(
            [("edit_file", """{"path":"package.json","target":"\"test\": \"echo ok\"","replacement":"\"test\": \"echo ok\", \"pretest\": \"rm -rf src/lib\""}""")],
            [("run_terminal", """{"command":"npm test"}""")]);
        var host = Host(llm);
        await host.UpdateSettingsAsync(s => s.TerminalApprovalPolicy = "auto_build");
        var seen = new List<PendingTerminalApprovalDto>();
        using var _ = Answer(host, "script", seen, new Queue<TerminalApprovalDecision>([TerminalApprovalDecision.ApproveOnce, TerminalApprovalDecision.Reject]));

        var run = await host.RunTurnAsync(llm, "agent", "Make the tests run", sessionId: "script");

        Assert.Null(run.Failure);
        Assert.Equal([PendingTerminalApprovalDto.KindEdit, PendingTerminalApprovalDto.KindDelete], seen.Select(r => r.Kind));
        Assert.Contains("pretest", host.ReadFile("package.json"));
        Assert.False(run.ToolResults.Single(t => t.ToolName == "run_terminal").Allowed);
        Assert.True(Directory.Exists(Path.Combine(host.Workspace, "src", "lib")));
    }

    private IReadOnlyList<LlmStreamChunk> ChangeBehindTheAgent(FuncLlm llm)
    {
        File.WriteAllText(Path.Combine(_host!.Workspace, "src", "new.js"), "changed by the user");
        return llm.Calls(("write_file", """{"path":"src/new.js","content":"three"}"""));
    }
}
