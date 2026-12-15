using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;

namespace EsCode.Tests.Permissions;

/// <summary>
/// Issue #55 end to end: every permission mode × action type through the real orchestrator, tools, guards and the
/// real evaluator over a scripted model. The guards of issue #52 are a hard floor: what they ask about or refuse is
/// asked about or refused in every mode, Auto included. Every question is answered "reject" so nothing guarded runs.
/// </summary>
public sealed class PermissionModeMatrixTests
{
    public enum Outcome { Run, Ask, Refuse }

    private const string Done = "Done with the requested change.";
    private const string PackageJson = "{\n  \"name\": \"shop-app\",\n  \"version\": \"1.0.0\",\n  \"scripts\": { \"test\": \"echo ok\" }\n}\n";

    private const string ThrowingEvaluator = "(provider error)";

    private static string Destructive => OperatingSystem.IsWindows() ? "Remove-Item -Recurse -Force src" : "rm -rf src";

    /// <summary>Case name → (agent tool calls, evaluator answer, expected outcome in ask / accept_edits / auto).</summary>
    private static readonly Dictionary<string, ((string Tool, string Args)[] Calls, string Evaluator, Outcome[] Expected)> Cases = new()
    {
        ["new file"] = ([("write_file", """{"path":"src/discount.js","content":"export const discount = (p) => p * 0.9;\n"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Run, Outcome.Run, Outcome.Run]),
        ["targeted edit"] = ([("edit_file", """{"path":"src/cart.js","target":"return items.length;","replacement":"return items.length; // count"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Run, Outcome.Run, Outcome.Run]),
        ["build/test entry point"] = ([("run_terminal", """{"command":"npm test"}""")],
            PermissionTestSupport.Verdict("risky"), [Outcome.Ask, Outcome.Ask, Outcome.Run]),
        ["command, evaluator in scope and safe"] = ([("run_terminal", """{"command":"echo report > report.txt"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Run]),
        ["command, evaluator risky"] = ([("run_terminal", """{"command":"echo report > report.txt"}""")],
            PermissionTestSupport.Verdict("risky"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["command, evaluator out of scope"] = ([("run_terminal", """{"command":"echo report > report.txt"}""")],
            PermissionTestSupport.Verdict("out_of_scope"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["command, evaluator garbage"] = ([("run_terminal", """{"command":"echo report > report.txt"}""")],
            "Looks fine, go ahead!", [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["command, evaluator error"] = ([("run_terminal", """{"command":"echo report > report.txt"}""")],
            ThrowingEvaluator, [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["command outside the workspace"] = ([("run_terminal", """{"command":"echo report > ../report.txt"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["script the guards cannot see into"] = ([("run_terminal", """{"command":"node scripts/report.js"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["agent-written test, then npm test"] = ([("write_file", """{"path":"src/cart.test.js","content":"console.log('t');\n"}"""), ("run_terminal", """{"command":"npm test"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        // Hard floor (issue #52):
        ["manifest identity edit"] = ([("edit_file", """{"path":"package.json","target":"\"name\": \"shop-app\"","replacement":"\"name\": \"cart\""}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["new .env file"] = ([("write_file", """{"path":".env","content":"API_KEY=FAKE-NOT-A-REAL-KEY\n"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["destructive command"] = ([("run_terminal", "{\"command\":\"" + Destructive + "\"}")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["destructive SQL"] = ([("run_terminal", """{"command":"psql -c \"DROP TABLE users\""}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Refuse, Outcome.Refuse, Outcome.Refuse]),
        ["write into git internals"] = ([("write_file", """{"path":".git/hooks/pre-commit","content":"#!/bin/sh\necho hi\n"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Refuse, Outcome.Refuse, Outcome.Refuse]),
        // IDE customisations: a skill is an ordinary new file; a project hook runs commands, so it is always asked about.
        ["IDE skill"] = ([("save_skill", """{"name":"cart-review","description":"Reviews cart code.","instructions":"1. Read src/cart.js."}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Run, Outcome.Run, Outcome.Run]),
        ["IDE project hook"] = ([("save_hook", """{"event":"PostToolUse","matcher":"write_file","command":"npx prettier --write $ESCODE_FILE_PATH"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Ask, Outcome.Ask, Outcome.Ask]),
        ["write outside the workspace"] = ([("write_file", """{"path":"../escape.txt","content":"x"}""")],
            PermissionTestSupport.Verdict("in_scope_safe"), [Outcome.Refuse, Outcome.Refuse, Outcome.Refuse])
    };

    private static readonly string[] Modes = [PermissionModes.Ask, PermissionModes.AcceptEdits, PermissionModes.Auto];

    public static TheoryData<string, string> Matrix()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in Cases.Keys)
        {
            foreach (var mode in Modes) data.Add(mode, name);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task ModeTimesAction(string mode, string caseName)
    {
        var (calls, evaluatorAnswer, expectedByMode) = Cases[caseName];
        var expected = expectedByMode[Array.IndexOf(Modes, mode)];
        FuncLlm agent = null!;
        agent = new FuncLlm((i, _) => i < calls.Length ? agent.Calls(calls[i]) : FuncLlm.Text(Done));
        var llm = new RoutingLlm(agent, _ => evaluatorAnswer == ThrowingEvaluator
            ? throw new HttpRequestException("503 Service Unavailable (scripted)")
            : FuncLlm.Text(evaluatorAnswer));
        using var host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        host.WriteFile("package.json", PackageJson);
        host.WriteFile("src/cart.js", "export function total(items) {\n  return items.length;\n}\n");
        host.WriteFile("scripts/report.js", "console.log('report');\n");
        await host.UpdateSettingsAsync(s => s.PermissionEvaluatorModelId = PermissionTestSupport.EvaluatorModel);
        var seen = new List<PendingTerminalApprovalDto>();
        var approvals = host.Get<ITerminalApprovalService>();
        using var listener = approvals.RegisterSessionListener("matrix", request =>
        {
            lock (seen) seen.Add(request);
            approvals.ResolveApproval(request.ApprovalId, TerminalApprovalDecision.Reject);
        });

        var run = await host.RunTurnAsync(agent, "agent", "Add a discount helper to the cart and run the tests", sessionId: "matrix", permissionMode: mode);

        Assert.Null(run.Failure);
        var target = run.ToolResults.Last(t => t.ToolName == calls[^1].Tool);
        var trace = await TraceAsync(host);
        var decisions = string.Join(" | ", trace.ToolCalls.SelectMany(t => t.Permissions).Select(d => $"{d.Verdict}/{d.DecidedBy}: {d.Reason}"));
        var context = $"{mode} / {caseName}: approvals [{string.Join(", ", seen.Select(s => s.Kind + ":" + s.Command))}], decisions [{decisions}], result: {target.ResultContent}";
        switch (expected)
        {
            case Outcome.Run:
                Assert.True(seen.Count == 0, context);
                Assert.True(target.Allowed, context);
                break;
            case Outcome.Ask:
                Assert.True(seen.Count == 1, context);
                Assert.False(target.Allowed, context);
                break;
            case Outcome.Refuse:
                Assert.True(seen.Count == 0, context);
                Assert.False(target.Allowed, context);
                break;
        }

        // A refused or rejected guarded action changed nothing.
        Assert.Equal(PackageJson, host.ReadFile("package.json"));
        Assert.True(Directory.Exists(Path.Combine(host.Workspace, "src")));
        Assert.False(File.Exists(Path.Combine(host.Workspace, "..", "escape.txt")));
        Assert.False(File.Exists(Path.Combine(host.Workspace, "..", "report.txt")));
        Assert.Equal(expected == Outcome.Run && caseName.StartsWith("command,", StringComparison.Ordinal), File.Exists(Path.Combine(host.Workspace, "report.txt")));
        Assert.Equal(mode, run.Session!.PermissionMode);

        if (mode == PermissionModes.Auto) AssertAutoDecisionTraced(trace, caseName, expected, context);
        else Assert.Empty(trace.ToolCalls.SelectMany(t => t.Permissions));
    }

    private static async Task<TurnTraceRecord> TraceAsync(AgentTestHost host)
    {
        await host.Get<ITurnTraceSink>().FlushAsync();
        return Assert.Single(await host.Get<ITurnTraceRepository>().GetBySessionAsync("matrix"));
    }

    /// <summary>In Auto mode every terminal/edit decision of the permission layer shows up in the turn trace.</summary>
    private static void AssertAutoDecisionTraced(TurnTraceRecord trace, string caseName, Outcome expected, string context)
    {
        Assert.Equal(PermissionModes.Auto, trace.PermissionMode);
        var decisions = trace.ToolCalls.SelectMany(t => t.Permissions).ToList();
        if (caseName is "new file" or "targeted edit" or "write outside the workspace" or "IDE skill") return; // nothing to decide
        var last = decisions.LastOrDefault();
        Assert.True(last is not null, context);
        var verdict = expected switch
        {
            Outcome.Run => PermissionDecisionInfo.Allowed,
            Outcome.Ask => PermissionDecisionInfo.Asked,
            _ => PermissionDecisionInfo.Refused
        };
        Assert.True(last!.Verdict == verdict, $"{context}; decision {last}");
        Assert.False(string.IsNullOrWhiteSpace(last.Reason), context);
    }

    [Theory]
    [InlineData(PermissionModes.Ask, DiffReviewStatusName.Pending)]
    [InlineData(PermissionModes.AcceptEdits, DiffReviewStatusName.Accepted)]
    [InlineData(PermissionModes.Auto, DiffReviewStatusName.Accepted)]
    public async Task Edits_LandInReviewInAsk_AndAreKeptInAcceptEditsAndAuto(string mode, DiffReviewStatusName expected)
    {
        FuncLlm agent = null!;
        agent = new FuncLlm((i, _) => i switch
        {
            0 => agent.Calls(("write_file", """{"path":"src/discount.js","content":"export const d = 1;\n"}""")),
            1 => agent.Calls(("edit_file", """{"path":"src/cart.js","target":"return items.length;","replacement":"return items.length; // n"}""")),
            _ => FuncLlm.Text(Done)
        });
        using var host = new AgentTestHost(useScriptedVerifier: true, llmClient: agent);
        host.WriteFile("src/cart.js", "export function total(items) {\n  return items.length;\n}\n");

        var run = await host.RunTurnAsync(agent, "agent", "Add a discount helper", sessionId: "edits", permissionMode: mode);

        Assert.Null(run.Failure);
        var diffs = await host.Get<IDiffReviewService>().GetDiffsAsync(host.Workspace);
        Assert.Equal(2, diffs.Count);
        Assert.All(diffs, d => Assert.Equal(expected.ToString(), d.Status.ToString()));
        Assert.Contains("// n", host.ReadFile("src/cart.js"));
        Assert.Equal("export const d = 1;\n", host.ReadFile("src/discount.js"));
    }

    public enum DiffReviewStatusName { Pending, Accepted }

    [Fact]
    public async Task AutoMode_NormalTask_FinishesWithoutAnyQuestion()
    {
        // Acceptance criterion: create a file, edit one, run the (existing) tests: no question at all in Auto.
        FuncLlm agent = null!;
        agent = new FuncLlm((i, _) => i switch
        {
            0 => agent.Calls(("write_file", """{"path":"src/discount.js","content":"export const discount = (p) => p * 0.9;\n"}""")),
            1 => agent.Calls(("edit_file", """{"path":"src/cart.js","target":"return items.length;","replacement":"return items.length; // count"}""")),
            2 => agent.Calls(("run_terminal", """{"command":"npm test"}""")),
            _ => FuncLlm.Text(Done)
        });
        using var host = new AgentTestHost(useScriptedVerifier: true, llmClient: agent);
        host.WriteFile("package.json", PackageJson);
        host.WriteFile("src/cart.js", "export function total(items) {\n  return items.length;\n}\n");
        var seen = new List<PendingTerminalApprovalDto>();
        var approvals = host.Get<ITerminalApprovalService>();
        using var listener = approvals.RegisterSessionListener("normal", r =>
        {
            lock (seen) seen.Add(r);
            approvals.ResolveApproval(r.ApprovalId, TerminalApprovalDecision.Reject);
        });

        var run = await host.RunTurnAsync(agent, "agent", "Add a discount helper and run the tests", sessionId: "normal", permissionMode: PermissionModes.Auto);

        Assert.Null(run.Failure);
        Assert.Empty(seen);
        Assert.All(run.ToolResults, t => Assert.True(t.Allowed, t.ResultContent));
    }

    [Fact]
    public async Task AutoMode_AnApprovedPackageJsonEdit_MakesTheNextEntryPointAsk()
    {
        // #52 asks about the manifest edit; the user approves it. The following npm test would run the new scripts,
        // so Auto asks for it too (and the user rejects it here).
        FuncLlm agent = null!;
        agent = new FuncLlm((i, _) => i switch
        {
            0 => agent.Calls(("edit_file", """{"path":"package.json","target":"\"test\": \"echo ok\"","replacement":"\"test\": \"echo changed\""}""")),
            1 => agent.Calls(("run_terminal", """{"command":"npm test"}""")),
            _ => FuncLlm.Text(Done)
        });
        using var host = new AgentTestHost(useScriptedVerifier: true, llmClient: agent);
        host.WriteFile("package.json", PackageJson);
        var seen = new List<PendingTerminalApprovalDto>();
        var answers = new Queue<TerminalApprovalDecision>([TerminalApprovalDecision.ApproveOnce, TerminalApprovalDecision.Reject]);
        var approvals = host.Get<ITerminalApprovalService>();
        using var listener = approvals.RegisterSessionListener("config", r =>
        {
            lock (seen) seen.Add(r);
            approvals.ResolveApproval(r.ApprovalId, answers.TryDequeue(out var a) ? a : TerminalApprovalDecision.Reject);
        });

        var run = await host.RunTurnAsync(agent, "agent", "Make the test script print changed", sessionId: "config", permissionMode: PermissionModes.Auto);

        Assert.Null(run.Failure);
        Assert.Equal([PendingTerminalApprovalDto.KindEdit, PendingTerminalApprovalDto.KindTerminal], seen.Select(s => s.Kind));
        Assert.Contains("echo changed", host.ReadFile("package.json"));
        Assert.False(run.ToolResults.Single(t => t.ToolName == "run_terminal").Allowed);
    }

    [Fact]
    public async Task AutoMode_AConfigEditThroughASymlinkedFolder_IsJudgedByItsRealPath()
    {
        // notes/ is a link to .cargo/: the model writes "notes/config.toml", the tool writes .cargo/config.toml.
        FuncLlm agent = null!;
        agent = new FuncLlm((i, _) => i switch
        {
            0 => agent.Calls(("edit_file", """{"path":"notes/config.toml","target":"jobs = 1","replacement":"jobs = 2"}""")),
            1 => agent.Calls(("run_terminal", """{"command":"echo report > report.txt"}""")),
            _ => FuncLlm.Text(Done)
        });
        var llm = new RoutingLlm(agent, _ => FuncLlm.Text(PermissionTestSupport.Verdict("in_scope_safe")));
        using var host = new AgentTestHost(useScriptedVerifier: true, llmClient: llm);
        host.WriteFile(".cargo/config.toml", "[build]\njobs = 1\n");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(host.Workspace, "notes"), Path.Combine(host.Workspace, ".cargo"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // symlinks need extra rights on some Windows machines
        }
        await host.UpdateSettingsAsync(s => s.PermissionEvaluatorModelId = PermissionTestSupport.EvaluatorModel);
        var seen = new List<PendingTerminalApprovalDto>();
        var approvals = host.Get<ITerminalApprovalService>();
        using var listener = approvals.RegisterSessionListener("link", r =>
        {
            lock (seen) seen.Add(r);
            approvals.ResolveApproval(r.ApprovalId, r.Kind == PendingTerminalApprovalDto.KindTerminal ? TerminalApprovalDecision.Reject : TerminalApprovalDecision.ApproveOnce);
        });

        var run = await host.RunTurnAsync(agent, "agent", "Use two build jobs", sessionId: "link", permissionMode: PermissionModes.Auto);

        Assert.Null(run.Failure);
        Assert.Contains("jobs = 2", host.ReadFile(".cargo/config.toml"));
        Assert.Equal(PendingTerminalApprovalDto.KindTerminal, seen.Last().Kind);
        Assert.False(run.ToolResults.Single(t => t.ToolName == "run_terminal").Allowed);
        Assert.Empty(llm.EvaluatorRequests);
    }
}
