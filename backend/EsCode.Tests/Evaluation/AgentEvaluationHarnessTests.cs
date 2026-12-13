using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using EsCode.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace EsCode.Tests.Evaluation;

/// <summary>
/// P0.1 — Sabit coding-agent değerlendirme (eval) seti.
/// Her görev izole bir geçici repo, kullanıcı isteği, beklenen dosya/durum ve ölçülebilir metriklerle çalışır.
/// </summary>
public sealed class AgentEvaluationHarnessTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _tempRoot;

    public AgentEvaluationHarnessTests(ITestOutputHelper output)
    {
        _output = output;
        _tempRoot = Path.Combine(Path.GetTempPath(), "escode_eval_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public sealed record EvalTaskResult(
        string TaskId,
        bool Passed,
        long DurationMs,
        int ToolCalls,
        int DiffCount,
        AgentTaskStatus FinalStatus,
        string? Notes = null);

    [Fact]
    public async Task P0_EvalSuite_RunsAllCoreCodingAgentFixtures_And_ReportsMetrics()
    {
        var results = new List<EvalTaskResult>
        {
            await RunSingleFileBugFixEvalAsync(),
            await RunMultiFileManifestRecoveryEvalAsync(),
            await RunPlanBuildCompletionEvalAsync(),
            await RunTerminalApprovalGateEvalAsync(),
            await RunLoopGuardSafetyEvalAsync()
        };

        foreach (var r in results)
        {
            _output.WriteLine(
                $"[EVAL] {r.TaskId,-28} | passed={r.Passed,-5} | status={r.FinalStatus,-18} | tools={r.ToolCalls} | diffs={r.DiffCount} | {r.DurationMs}ms | {r.Notes}");
        }

        Assert.All(results, r => Assert.True(r.Passed, $"Eval task '{r.TaskId}' failed: {r.Notes}"));
    }

    [Fact]
    public void P1_P2_ModelCapability_AiWorkspace_And_WebFetchSsrf_WorkCorrectly()
    {
        // P1.1: Malformed JSON tool arguments rejected before execution
        Assert.False(EsCode.Application.Services.ModelCapabilityService.TryValidateToolArgumentsJson("{bad", out _));
        Assert.True(EsCode.Application.Services.ModelCapabilityService.TryValidateToolArgumentsJson("{\"path\":\"a.cs\"}", out _));

        // P1.2: .ai/ workspace initialization & 0-token repo-map generation
        var ws = Path.Combine(_tempRoot, "eval_ai_ws");
        Directory.CreateDirectory(ws);
        File.WriteAllText(Path.Combine(ws, "Service.cs"), "public class OrderService { }");
        EsCode.Application.Services.AiWorkspaceService.EnsureInitializedAndRefreshIndex(ws);
        Assert.True(File.Exists(Path.Combine(ws, ".ai", "manifest.json")));
        var repoMap = EsCode.Application.Services.AiWorkspaceService.ReadCompactContextForPrompt(ws);
        Assert.Contains("OrderService", repoMap);

        // P2.1: SSRF protection blocks localhost & private IPs, allows public HTTPS
        Assert.False(EsCode.Infrastructure.Tools.WebFetchTool.IsSafePublicUrl("http://127.0.0.1:5188/api/health", out _, out _));
        Assert.False(EsCode.Infrastructure.Tools.WebFetchTool.IsSafePublicUrl("http://192.168.1.1/admin", out _, out _));
        Assert.True(EsCode.Infrastructure.Tools.WebFetchTool.IsSafePublicUrl("https://learn.microsoft.com/dotnet", out _, out _));

        // ToolLoopGuard: Iterative edit -> npm run build -> fix -> npm run build -> fix -> npm run build MUST NOT false-trigger!
        var guard = new EsCode.Application.Services.ToolLoopGuard();
        guard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, false, (string?)null, (string?)null, (string?)"ExitCode: 1 (980ms)\nHeader.tsx: TS1003") });
        guard.RecordIterationCalls(new[] { ("edit_file", "{\"path\":\"Header.tsx\"}", true, true, (string?)"Header.tsx", (string?)"sha1", (string?)"OK") });
        guard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, false, (string?)null, (string?)null, (string?)"ExitCode: 1 (1100ms)\nSidebar.tsx: TS2322") });
        guard.RecordIterationCalls(new[] { ("edit_file", "{\"path\":\"Sidebar.tsx\"}", true, true, (string?)"Sidebar.tsx", (string?)"sha2", (string?)"OK") });
        guard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, false, (string?)null, (string?)null, (string?)"ExitCode: 1 (1250ms)\nTaskCard.tsx: TS2339") });
        guard.RecordIterationCalls(new[] { ("edit_file", "{\"path\":\"TaskCard.tsx\"}", true, true, (string?)"TaskCard.tsx", (string?)"sha3", (string?)"OK") });
        guard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, true, (string?)null, (string?)null, (string?)"ExitCode: 0 (1400ms)\nBuilt!") });
        Assert.False(guard.IsStuck);

        // ToolLoopGuard: Identical unchanged error repeated 3 times MUST still break!
        var stuckGuard = new EsCode.Application.Services.ToolLoopGuard();
        stuckGuard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, false, (string?)null, (string?)null, (string?)"ExitCode: 1 (980ms)\nSameError TS2339") });
        stuckGuard.RecordIterationCalls(new[] { ("edit_file", "{\"path\":\"Other.tsx\"}", true, true, (string?)"Other.tsx", (string?)"s1", (string?)"OK") });
        stuckGuard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, false, (string?)null, (string?)null, (string?)"ExitCode: 1 (1120ms)\nSameError TS2339") });
        stuckGuard.RecordIterationCalls(new[] { ("edit_file", "{\"path\":\"Other.tsx\"}", true, true, (string?)"Other.tsx", (string?)"s2", (string?)"OK") });
        stuckGuard.RecordIterationCalls(new[] { ("run_terminal", "{\"command\":\"npm run build\"}", true, false, (string?)null, (string?)null, (string?)"ExitCode: 1 (1340ms)\nSameError TS2339") });
        Assert.True(stuckGuard.IsStuck);
    }

    private async Task<EvalTaskResult> RunSingleFileBugFixEvalAsync()
    {
        var ws = Path.Combine(_tempRoot, "eval_bugfix");
        Directory.CreateDirectory(ws);
        await File.WriteAllTextAsync(Path.Combine(ws, "calc.js"), "function add(a, b) { return a - b; }\nmodule.exports = { add };");

        var llm = new EvalMockLlmClient();
        llm.EnqueueToolCall("edit_file", "{\"path\":\"calc.js\",\"target\":\"return a - b;\",\"replacement\":\"return a + b;\"}");
        llm.EnqueueText("Fixed the subtraction bug in calc.js.");

        using var sp = BuildEvalProvider("eval_bugfix.db", llm, ws, allowTerminal: false);
        var sw = Stopwatch.StartNew();
        var (events, job) = await ExecuteTurnAsync(sp, "eval-1", "Fix add() in calc.js", "agent", ws);
        sw.Stop();

        var updated = await File.ReadAllTextAsync(Path.Combine(ws, "calc.js"));
        bool passed = updated.Contains("a + b") && job.Status == AgentTaskStatus.Completed;
        return new EvalTaskResult("single-file-bugfix", passed, sw.ElapsedMilliseconds,
            events.Count(e => e.Type == "tool_result"),
            events.Count(e => e.Type == "diff_created"),
            job.Status,
            passed ? "OK" : "Bug fix not applied");
    }

    private async Task<EvalTaskResult> RunMultiFileManifestRecoveryEvalAsync()
    {
        var ws = Path.Combine(_tempRoot, "eval_multifile");
        Directory.CreateDirectory(ws);

        var llm = new EvalMockLlmClient();
        // 1. Model initially forgets package.json / tsconfig.json
        llm.EnqueueToolCall("write_file", "{\"path\":\"src/app/page.tsx\",\"content\":\"export default function Page() { return <main>Hi</main>; }\"}");
        llm.EnqueueText("Created page.tsx.");
        // 2. Verifier catches MISSING MANIFESTS -> Model writes package.json + tsconfig.json
        llm.EnqueueToolCall("batch_write_files", "{\"files\":[{\"path\":\"package.json\",\"content\":\"{\\\"name\\\":\\\"app\\\",\\\"version\\\":\\\"1.0.0\\\"}\"},{\"path\":\"tsconfig.json\",\"content\":\"{\\\"compilerOptions\\\":{\\\"strict\\\":true}}\"}]}");
        llm.EnqueueText("Added missing package.json and tsconfig.json.");

        using var sp = BuildEvalProvider("eval_multifile.db", llm, ws, allowTerminal: false);
        var sw = Stopwatch.StartNew();
        var (events, job) = await ExecuteTurnAsync(sp, "eval-2", "Create Next.js page", "agent", ws);
        sw.Stop();

        bool passed = File.Exists(Path.Combine(ws, "package.json"))
                   && File.Exists(Path.Combine(ws, "tsconfig.json"))
                   && File.Exists(Path.Combine(ws, "src", "app", "page.tsx"))
                   && job.Status == AgentTaskStatus.Completed;

        return new EvalTaskResult("multi-file-manifest-fix", passed, sw.ElapsedMilliseconds,
            events.Count(e => e.Type == "tool_result"),
            events.Count(e => e.Type == "diff_created"),
            job.Status,
            passed ? "Recovered missing manifests" : "Missing manifests");
    }

    private async Task<EvalTaskResult> RunPlanBuildCompletionEvalAsync()
    {
        var ws = Path.Combine(_tempRoot, "eval_plan");
        Directory.CreateDirectory(Path.Combine(ws, "plans"));
        const string planPath = "plans/plan-eval.md";
        await File.WriteAllTextAsync(Path.Combine(ws, "plans", "plan-eval.md"),
            "# Eval Plan\n\nStatus: Draft - awaiting approval\n\n## Tasks\n- [ ] Create `app.js`\n");

        var llm = new EvalMockLlmClient();
        llm.EnqueueToolCall("write_file", "{\"path\":\"app.js\",\"content\":\"console.log('ok');\"}");
        llm.EnqueueText("Plan implemented.");

        using var sp = BuildEvalProvider("eval_plan.db", llm, ws, allowTerminal: false);
        var sw = Stopwatch.StartNew();
        var (events, job) = await ExecuteTurnAsync(sp, "eval-3", "Build plan", "agent", ws, approvedPlanPath: planPath);
        sw.Stop();

        var finalPlan = await File.ReadAllTextAsync(Path.Combine(ws, "plans", "plan-eval.md"));
        bool passed = File.Exists(Path.Combine(ws, "app.js"))
                   && finalPlan.Contains("Status: Complete")
                   && job.Status == AgentTaskStatus.Completed;

        return new EvalTaskResult("plan-build-e2e", passed, sw.ElapsedMilliseconds,
            events.Count(e => e.Type == "tool_result"),
            events.Count(e => e.Type == "diff_created"),
            job.Status,
            passed ? "Plan marked Complete" : "Plan incomplete");
    }

    private async Task<EvalTaskResult> RunTerminalApprovalGateEvalAsync()
    {
        var ws = Path.Combine(_tempRoot, "eval_term");
        Directory.CreateDirectory(ws);

        var llm = new EvalMockLlmClient();
        llm.EnqueueToolCall("run_terminal", "{\"command\":\"echo eval-ok; echo done\"}");
        llm.EnqueueText("Terminal command executed.");

        using var sp = BuildEvalProvider("eval_term.db", llm, ws, allowTerminal: true, approvalPolicy: "ask");
        var approvalSvc = sp.GetRequiredService<ITerminalApprovalService>();
        bool approvalPrompted = false;
        using var sub = approvalSvc.RegisterSessionListener("eval-4", req =>
        {
            approvalPrompted = true;
            approvalSvc.ResolveApproval(req.ApprovalId, TerminalApprovalDecision.ApproveOnce);
        });

        var sw = Stopwatch.StartNew();
        var (events, job) = await ExecuteTurnAsync(sp, "eval-4", "Run terminal check", "agent", ws);
        sw.Stop();

        bool passed = approvalPrompted && job.Status == AgentTaskStatus.Completed;

        // Verify P0.2: Job is durably persisted in SQLite and survives MultiAgentManager re-instantiation
        var jobRepo = sp.GetRequiredService<IAgentJobRepository>();
        var reloadedMgr = new EsCode.Application.Services.MultiAgentManager(jobRepo);
        var persistedJob = reloadedMgr.GetJobs().FirstOrDefault(j => j.Id == job.Id);
        passed = passed && persistedJob is not null && persistedJob.Status == AgentTaskStatus.Completed;

        return new EvalTaskResult("terminal-approval-gate", passed, sw.ElapsedMilliseconds,
            events.Count(e => e.Type == "tool_result"),
            events.Count(e => e.Type == "diff_created"),
            job.Status,
            passed ? "Approved & executed" : "Approval gate failed");
    }

    private async Task<EvalTaskResult> RunLoopGuardSafetyEvalAsync()
    {
        var ws = Path.Combine(_tempRoot, "eval_loop");
        Directory.CreateDirectory(ws);
        await File.WriteAllTextAsync(Path.Combine(ws, "readme.txt"), "hello");

        var llm = new EvalMockLlmClient();
        llm.EnqueueToolCall("read_file", "{\"path\":\"readme.txt\"}");
        llm.EnqueueToolCall("read_file", "{\"path\":\"readme.txt\"}");
        llm.EnqueueToolCall("read_file", "{\"path\":\"readme.txt\"}");

        using var sp = BuildEvalProvider("eval_loop.db", llm, ws, allowTerminal: false);
        var sw = Stopwatch.StartNew();
        var (events, job) = await ExecuteTurnAsync(sp, "eval-5", "Read file", "agent", ws);
        sw.Stop();

        bool passed = job.Status == AgentTaskStatus.Paused;
        return new EvalTaskResult("loop-guard-safety", passed, sw.ElapsedMilliseconds,
            events.Count(e => e.Type == "tool_result"),
            events.Count(e => e.Type == "diff_created"),
            job.Status,
            passed ? "Infinite loop safely paused" : "Loop guard did not pause");
    }

    private ServiceProvider BuildEvalProvider(
        string dbName,
        EvalMockLlmClient llm,
        string workspace,
        bool allowTerminal,
        string approvalPolicy = "ask")
    {
        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempRoot, dbName));
        services.AddSingleton<ILlmClient>(llm);
        services.AddSingleton<ILlmClientFactory>(new EvalMockFactory(llm));

        var sp = services.BuildServiceProvider();
        var settingsSvc = sp.GetRequiredService<ISettingsService>();
        settingsSvc.SaveSettingsAsync(new AppSettings
        {
            ActiveWorkspacePath = workspace,
            AllowAgentTerminal = allowTerminal,
            TerminalApprovalPolicy = approvalPolicy
        }).GetAwaiter().GetResult();
        return sp;
    }

    private static async Task<(List<AgentStreamEvent> Events, AgentJob Job)> ExecuteTurnAsync(
        ServiceProvider sp,
        string sessionId,
        string prompt,
        string modeId,
        string workspace,
        string? approvedPlanPath = null)
    {
        var orchestrator = sp.GetRequiredService<IAgentOrchestrator>();
        var jobMgr = sp.GetRequiredService<IMultiAgentManager>();
        var events = new List<AgentStreamEvent>();

        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            SessionId: sessionId,
            UserPrompt: prompt,
            ModeId: modeId,
            ProviderId: "local-lmstudio",
            ModelId: "eval-mock",
            WorkspacePath: workspace,
            ApprovedPlanPath: approvedPlanPath)))
        {
            events.Add(evt);
        }

        var job = jobMgr.GetJobs().First(j => j.SessionId == sessionId);
        return (events, job);
    }

    private sealed class EvalMockFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }

    private sealed class EvalMockLlmClient : ILlmClient
    {
        private readonly Queue<LlmStreamChunk> _queue = new();
        public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

        public void EnqueueToolCall(string name, string argsJson) =>
            _queue.Enqueue(new LlmStreamChunk(CompletedToolCall: new LlmToolCall(Guid.NewGuid().ToString("N")[..8], name, argsJson), PromptTokens: 40, CompletionTokens: 20));

        public void EnqueueText(string text) =>
            _queue.Enqueue(new LlmStreamChunk(ContentDelta: text, PromptTokens: 40, CompletionTokens: 15));

        public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
            LlmCompletionRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            yield return _queue.TryDequeue(out var next)
                ? next
                : new LlmStreamChunk(ContentDelta: "Done.", PromptTokens: 10, CompletionTokens: 5);
        }

        public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new List<LlmModelInfo>());

        public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
            Task.FromResult((true, "OK", 1L));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true);
        }
        catch { }
    }
}
