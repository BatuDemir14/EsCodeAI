using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests;

public sealed class EsCodeArchitectureAndIntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly ServiceProvider _provider;

    public EsCodeArchitectureAndIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EsCodeTests_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "test_state.db");

        var services = new ServiceCollection();
        services.AddEsCodeCore(_dbPath);
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        _provider = services.BuildServiceProvider();
    }

    [Fact]
    public async Task SecretProtector_EncryptsApiKeys_NeverStoresPlaintext()
    {
        var protector = _provider.GetRequiredService<ISecretProtector>();
        var settingsSvc = _provider.GetRequiredService<ISettingsService>();

        const string rawKey = "sk-live-super-secret-key-987654";
        var saved = await settingsSvc.SaveProviderAsync(new LlmProviderConfig
        {
            Id = "test-openai",
            Name = "Test OpenAI",
            BaseUrl = "https://api.openai.com/v1",
            DefaultModel = "gpt-4.1"
        }, rawKey);

        Assert.NotEqual(rawKey, saved.EncryptedApiKey);
        Assert.DoesNotContain("super-secret", saved.EncryptedApiKey);

        var decrypted = await settingsSvc.GetDecryptedApiKeyAsync("test-openai");
        Assert.Equal(rawKey, decrypted);
        Assert.Equal("sk-l••••7654", protector.Mask(decrypted));
    }

    [Fact]
    public async Task ModePolicies_And_DefaultDenyToolBroker_EnforceModeAndSettingsBoundaries()
    {
        var modeService = _provider.GetRequiredService<IModePolicyService>();
        var broker = _provider.GetRequiredService<IToolBroker>();
        var workspace = Path.Combine(_tempDir, "ws1");
        Directory.CreateDirectory(workspace);

        var settings = new AppSettings { ActiveWorkspacePath = workspace };

        // 1. Ask mode MUST block write_file and run_terminal
        var askMode = await modeService.GetModeAsync("ask");
        var askWrite = await broker.ExecuteToolAsync(
            new LlmToolCall("1", "write_file", "{\"path\":\"hack.txt\",\"content\":\"nope\"}"),
            new ToolExecutionContext(workspace, askMode, settings));

        Assert.False(askWrite.Allowed);
        Assert.False(File.Exists(Path.Combine(workspace, "hack.txt")));

        // 2. Plan mode MUST block write_file and mutating terminal commands
        var planMode = await modeService.GetModeAsync("plan");
        var planWrite = await broker.ExecuteToolAsync(
            new LlmToolCall("2", "write_file", "{\"path\":\"plan.txt\",\"content\":\"nope\"}"),
            new ToolExecutionContext(workspace, planMode, settings));
        Assert.False(planWrite.Allowed);

        var planMutatingCmd = await broker.ExecuteToolAsync(
            new LlmToolCall("3", "run_terminal", "{\"command\":\"New-Item -Path a.txt -ItemType File\"}"),
            new ToolExecutionContext(workspace, planMode, settings));
        Assert.False(planMutatingCmd.Allowed);

        // 3. Agent mode allows write_file, UNTIL AllowAgentFileWrite is disabled in Settings
        var agentMode = await modeService.GetModeAsync("agent");
        var agentWrite = await broker.ExecuteToolAsync(
            new LlmToolCall("4", "write_file", "{\"path\":\"hello.cs\",\"content\":\"class Hello {}\"}"),
            new ToolExecutionContext(workspace, agentMode, settings));
        Assert.True(agentWrite.Allowed);
        Assert.True(agentWrite.Success);
        Assert.True(File.Exists(Path.Combine(workspace, "hello.cs")));

        var restrictedSettings = new AppSettings { ActiveWorkspacePath = workspace, AllowAgentFileWrite = false };
        var blockedBySettings = await broker.ExecuteToolAsync(
            new LlmToolCall("5", "write_file", "{\"path\":\"hello2.cs\",\"content\":\"class Hello2 {}\"}"),
            new ToolExecutionContext(workspace, agentMode, restrictedSettings));
        Assert.False(blockedBySettings.Allowed);
    }

    [Fact]
    public void WorkspaceService_BlocksPathTraversalOutsideWorkspace()
    {
        var wsService = _provider.GetRequiredService<IWorkspaceService>();
        var workspace = Path.Combine(_tempDir, "ws_sec");
        Directory.CreateDirectory(workspace);

        Assert.Throws<UnauthorizedAccessException>(() =>
            wsService.ValidateAndResolvePath(workspace, "../../Windows/System32/cmd.exe"));
    }

    [Fact]
    public async Task DiffReviewService_SupportsCheckpointRollback_And_DetectsStaleEdits()
    {
        var diffService = _provider.GetRequiredService<IDiffReviewService>();
        var workspace = Path.Combine(_tempDir, "ws_diff");
        Directory.CreateDirectory(workspace);
        var targetFile = Path.Combine(workspace, "Calculator.cs");
        await File.WriteAllTextAsync(targetFile, "public class Calculator { public int Add(int a, int b) => a + b; }");

        var diff = await diffService.ProposeFileChangeAsync(
            workspace,
            "Calculator.cs",
            "public class Calculator { public int Add(int a, int b) => a + b; public int Sub(int a, int b) => a - b; }",
            applyToDiskWithCheckpoint: true);

        Assert.Equal(DiffReviewStatus.Pending, diff.Status);
        Assert.Contains("Sub(", await File.ReadAllTextAsync(targetFile));

        // Rejecting reverts file to exact original state
        var rejected = await diffService.RejectDiffAsync(diff.Id);
        Assert.Equal(DiffReviewStatus.Rejected, rejected.Status);
        Assert.DoesNotContain("Sub(", await File.ReadAllTextAsync(targetFile));

        // Propose again, then simulate external manual edit -> Stale conflict detected
        var diff2 = await diffService.ProposeFileChangeAsync(
            workspace,
            "Calculator.cs",
            "public class Calculator { /* v2 */ }",
            applyToDiskWithCheckpoint: true);

        await File.WriteAllTextAsync(targetFile, "public class Calculator { /* user manual edit */ }");
        await Assert.ThrowsAsync<InvalidOperationException>(() => diffService.RejectDiffAsync(diff2.Id));
    }

    [Fact]
    public async Task LiveLmStudio_AgentMode_CanDiscoverModel_And_WriteWorkingCode()
    {
        var settingsSvc = _provider.GetRequiredService<ISettingsService>();
        var factory = _provider.GetRequiredService<ILlmClientFactory>();
        var orchestrator = _provider.GetRequiredService<IAgentOrchestrator>();

        var lmProvider = await settingsSvc.GetProviderAsync("local-lmstudio");
        Assert.NotNull(lmProvider);

        var client = factory.CreateClient(lmProvider!.Kind);
        var (online, _, _) = await client.TestConnectionAsync(lmProvider, string.Empty, lmProvider.DefaultModel);
        if (!online)
        {
            // Skip live LLM assertion only if local server isn't running
            return;
        }

        var workspace = Path.Combine(_tempDir, "ws_live_agent");
        Directory.CreateDirectory(workspace);

        var events = new List<AgentStreamEvent>();
        var req = new ChatTurnRequest(
            SessionId: "live-test-session",
            UserPrompt: "Güzel çalışan tek dosyalık bir HTML sayaç uygulaması yaz.",
            ModeId: "agent",
            ProviderId: "local-lmstudio",
            ModelId: "google/gemma-4-12b-qat",
            WorkspacePath: workspace);

        await foreach (var evt in orchestrator.RunChatTurnAsync(req))
        {
            events.Add(evt);
        }

        Assert.DoesNotContain(events, e => e.Type == "error");
        Assert.Contains(events, e => e.Type == "tool_result" && e.Tool?.ToolName is "write_file" or "edit_file" or "batch_write_files" && e.Tool.Success);
        Assert.Contains(events, e => e.Type == "tool_result" && e.Tool?.ToolName == "verify_changes");
        Assert.Contains(events, e => e.Type == "diff_created" && e.Diff != null);
        Assert.Contains(events, e => e.Type == "usage" && (e.PromptTokens ?? 0) > 0 && (e.CompletionTokens ?? 0) > 0);
        var createdFiles = Directory.GetFiles(workspace, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(createdFiles);
    }

    [Fact]
    public async Task ContextEngine_IncludesActiveFileAndUnsavedBuffer_And_EnforcesTokenBudget()
    {
        var contextEngine = _provider.GetRequiredService<IContextEngine>();
        var workspace = Path.Combine(_tempDir, "ws_ctx");
        Directory.CreateDirectory(workspace);
        await File.WriteAllTextAsync(Path.Combine(workspace, "Service.cs"), "public class DiskVersion {}");

        // 1. Without selection and without unsaved buffer -> reads disk content automatically
        var (diskCtx, _) = await contextEngine.BuildContextAsync(
            workspace, "Explain Service", "Service.cs", activeFileContent: null, selectedCode: null, attachedFiles: null, maxContextTokens: 4000);
        Assert.Contains("DiskVersion", diskCtx);

        // 2. With live unsaved editor buffer -> prioritizes live buffer over stale disk
        var (liveCtx, _) = await contextEngine.BuildContextAsync(
            workspace, "Explain Service", "Service.cs", activeFileContent: "public class LiveUnsavedBufferVersion {}", selectedCode: null, attachedFiles: null, maxContextTokens: 4000);
        Assert.Contains("LiveUnsavedBufferVersion", liveCtx);
        Assert.DoesNotContain("DiskVersion", liveCtx);

        // 3. TruncateToTokenBudget enforces upper token cap while preserving head & tail
        var huge = string.Join("\n", Enumerable.Range(1, 2000).Select(i => $"public void Method_{i}() {{ var x = {i}; }}"));
        var truncated = contextEngine.TruncateToTokenBudget(huge, maxTokens: 300);
        Assert.True(contextEngine.EstimateTokens(truncated) <= 340);
        Assert.Contains("Method_1", truncated);
    }

    [Fact]
    public async Task WorkspaceService_RespectsGitignore_And_RanksSymbolDeclarationsFirst()
    {
        var wsService = _provider.GetRequiredService<IWorkspaceService>();
        var workspace = Path.Combine(_tempDir, "ws_search");
        Directory.CreateDirectory(workspace);
        Directory.CreateDirectory(Path.Combine(workspace, "ignored_cache"));

        await File.WriteAllTextAsync(Path.Combine(workspace, ".gitignore"), "ignored_cache/\n*.secret.cs\n");
        await File.WriteAllTextAsync(Path.Combine(workspace, "ignored_cache", "OrderEngine.cs"), "public class OrderEngine {}");
        await File.WriteAllTextAsync(Path.Combine(workspace, "keys.secret.cs"), "public class OrderEngine {}");
        await File.WriteAllTextAsync(Path.Combine(workspace, "AConsumer.cs"), "// Uses OrderEngine somewhere in comments");
        await File.WriteAllTextAsync(Path.Combine(workspace, "OrderEngine.cs"), "public class OrderEngine\n{\n    public void Process() {}\n}");

        var hits = await wsService.SearchInWorkspaceAsync(workspace, "OrderEngine");

        Assert.DoesNotContain(hits, h => h.RelativePath.Contains("ignored_cache"));
        Assert.DoesNotContain(hits, h => h.RelativePath.Contains("secret.cs"));
        Assert.NotEmpty(hits);
        Assert.Equal("OrderEngine.cs", hits[0].RelativePath);
    }

    [Fact]
    public async Task CodeVerificationService_CatchesSyntaxErrors_And_PassesValidCode()
    {
        var verifier = _provider.GetRequiredService<ICodeVerificationService>();
        var workspace = Path.Combine(_tempDir, "ws_verify");
        Directory.CreateDirectory(workspace);

        var brokenHtmlPath = Path.Combine(workspace, "broken.html");
        var brokenHtml = "<html><body><script>function test() { if (true) { console.log(1); }</script></body></html>";
        await File.WriteAllTextAsync(brokenHtmlPath, brokenHtml);

        var failRes = await verifier.VerifyChangesAsync(
            workspace,
            new List<PendingDiffChange> { new() { RelativePath = "broken.html", ProposedContent = brokenHtml } },
            new AppSettings());
        Assert.True(failRes.Executed);
        Assert.False(failRes.Passed);

        var validHtml = "<html><body><script>function test() { if (true) { console.log(1); } }</script></body></html>";
        await File.WriteAllTextAsync(brokenHtmlPath, validHtml);

        var passRes = await verifier.VerifyChangesAsync(
            workspace,
            new List<PendingDiffChange> { new() { RelativePath = "broken.html", ProposedContent = validHtml } },
            new AppSettings());
        Assert.True(passRes.Executed);
        Assert.True(passRes.Passed);
    }

    [Fact]
    public void ToolBroker_SeparatesParallelSafeReadTools_From_SequentialMutatingTools()
    {
        var broker = _provider.GetRequiredService<IToolBroker>();

        Assert.True(broker.IsToolConcurrencySafe("read_file"));
        Assert.True(broker.IsToolConcurrencySafe("list_directory"));
        Assert.True(broker.IsToolConcurrencySafe("search_code"));
        Assert.True(broker.IsToolConcurrencySafe("git_status"));
        Assert.True(broker.IsToolConcurrencySafe("git_diff"));

        Assert.False(broker.IsToolConcurrencySafe("write_file"));
        Assert.False(broker.IsToolConcurrencySafe("edit_file"));
        Assert.False(broker.IsToolConcurrencySafe("run_terminal"));
    }

    [Fact]
    public void CalculateTokenBudgets_UsesMinForModelCap_And_NeverOverflowsSmallContextWindows()
    {
        // Primary #1: User setting 8192 MUST NOT exceed model's 4096 MaxOutputTokens cap
        var (avail32k, maxOut32k) = EsCode.Application.Services.AgentOrchestrator.CalculateTokenBudgets(
            contextWindow: 32768, modelMaxOutputTokens: 4096, userDesiredMaxTokens: 8192);
        Assert.Equal(4096, maxOut32k);
        Assert.True(avail32k + maxOut32k <= 32768);

        // Small 2048-token local model window MUST NOT underflow or exceed 2048 total
        var (avail2k, maxOut2k) = EsCode.Application.Services.AgentOrchestrator.CalculateTokenBudgets(
            contextWindow: 2048, modelMaxOutputTokens: 4096, userDesiredMaxTokens: 8192);
        Assert.True(maxOut2k <= 820);
        Assert.True(avail2k >= 256);
        Assert.True(avail2k + maxOut2k <= 2048);
    }

    [Fact]
    public async Task CodeVerificationService_ValidatesProposedContentOffDisk_And_ChecksMixedLanguages()
    {
        var verifier = _provider.GetRequiredService<ICodeVerificationService>();
        var workspace = Path.Combine(_tempDir, "ws_offdisk_verify");
        Directory.CreateDirectory(workspace);

        // Disk has VALID json, while staged off-disk ProposedContent has INVALID json!
        await File.WriteAllTextAsync(Path.Combine(workspace, "app.json"), "{\"validOnDisk\": true}");
        await File.WriteAllTextAsync(Path.Combine(workspace, "logic.ts"), "export function ok() { return 1; }");

        var offDiskSettings = new AppSettings
        {
            ApplyChangesImmediatelyWithCheckpoint = false,
            AllowAgentTerminal = false
        };

        var changes = new List<PendingDiffChange>
        {
            new() { RelativePath = "app.json", ProposedContent = "{\"brokenProposed\": " },
            new() { RelativePath = "logic.ts", ProposedContent = "export function brokenTs() { if (true) { return 1; }" }
        };

        var res = await verifier.VerifyChangesAsync(workspace, changes, offDiskSettings);
        Assert.True(res.Executed);
        Assert.False(res.Passed);
        // Both JSON and TS static verifiers ran (not short-circuited by else-if!)
        Assert.Contains("app.json", res.Summary);
        Assert.Contains("logic.ts", res.Summary);
    }

    [Fact]
    public async Task AgentOrchestrator_ReVerifiesAfterAutoFix_And_FlagsUnverifiedIfStillBroken()
    {
        var workspace = Path.Combine(_tempDir, "ws_reverify");
        Directory.CreateDirectory(workspace);

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "reverify.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        var scriptedLlm = new ScriptedMockLlmClient();
        services.AddSingleton<ILlmClient>(scriptedLlm);
        services.AddSingleton<ILlmClientFactory>(new SingleMockClientFactory(scriptedLlm));

        using var sp = services.BuildServiceProvider();
        var orchestrator = sp.GetRequiredService<IAgentOrchestrator>();
        var jobMgr = sp.GetRequiredService<IMultiAgentManager>();

        // Scenario 1: Turn 1 writes broken JSON -> Verify #1 fails -> Auto-fix writes valid JSON -> Verify #2 RE-RUNS and PASSES!
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"settings.json\",\"content\":\"{\\\"broken\\\": \"}");
        scriptedLlm.EnqueueText("Wrote initial settings.json.");
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"settings.json\",\"content\":\"{\\\"fixed\\\": true}\"}");
        scriptedLlm.EnqueueText("Fixed the JSON syntax error.");

        var events = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            "sess-reverify-1", "Create settings.json", "agent", "local-lmstudio", "mock-model", workspace)))
        {
            events.Add(evt);
        }

        var verifyResults = events
            .Where(e => e.Type == "tool_result" && e.Tool?.ToolName == "verify_changes")
            .Select(e => e.Tool!)
            .ToList();

        Assert.Equal(2, verifyResults.Count);
        Assert.False(verifyResults[0].Success); // Initial verification failed
        Assert.True(verifyResults[1].Success);  // Post-fix re-verification ran and passed!
        Assert.Equal(AgentTaskStatus.Completed, jobMgr.GetJobs().First(j => j.SessionId == "sess-reverify-1").Status);

        // Scenario 2: Model never fixes the broken JSON -> job MUST NOT be marked Completed!
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"bad.json\",\"content\":\"{\\\"stillBroken\\\": \"}");
        scriptedLlm.EnqueueText("Created bad.json.");
        scriptedLlm.EnqueueText("I think it looks fine.");
        scriptedLlm.EnqueueText("Still didn't change it.");

        var failEvents = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            "sess-reverify-2", "Create bad.json", "agent", "local-lmstudio", "mock-model", workspace)))
        {
            failEvents.Add(evt);
        }

        var job2 = jobMgr.GetJobs().First(j => j.SessionId == "sess-reverify-2");
        Assert.Equal(AgentTaskStatus.WaitingForApproval, job2.Status);
    }

    [Fact]
    public async Task PlanWorkflow_SavesMarkdown_And_BuildsTheSelectedPlanFileToCompletion()
    {
        var workspace = Path.Combine(_tempDir, "ws_plan_workflow");
        Directory.CreateDirectory(Path.Combine(workspace, "src"));
        await File.WriteAllTextAsync(Path.Combine(workspace, "README.md"), "Repository overview for the Jira workflow project.");
        await File.WriteAllTextAsync(
            Path.Combine(workspace, "src", "AuthService.cs"),
            "// Authentication pattern: AuthServicePolicyMarker\npublic class AuthService { public void Search() {} }");

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "plan-workflow.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        var scriptedLlm = new ScriptedMockLlmClient();
        services.AddSingleton<ILlmClient>(scriptedLlm);
        services.AddSingleton<ILlmClientFactory>(new SingleMockClientFactory(scriptedLlm));

        using var sp = services.BuildServiceProvider();
        var orchestrator = sp.GetRequiredService<IAgentOrchestrator>();
        var jobManager = sp.GetRequiredService<IMultiAgentManager>();

        scriptedLlm.EnqueueToolCall("read_file", "{\"path\":\"src/AuthService.cs\"}");
        scriptedLlm.EnqueueText("""
# Implementation Plan

## Evidence and scope
- Reuse the existing AuthService pattern.

## Tasks
- [ ] Add a Feature class in `src/Feature.cs`.
- [ ] Verify the implementation.

## Acceptance criteria
- Feature.Run executes without syntax errors.
""");

        var planEvents = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            "sess-plan-create",
            "Extend AuthService workflow",
            "plan",
            "local-lmstudio",
            "mock-model",
            workspace)))
        {
            planEvents.Add(evt);
        }

        var savePlanRecord = Assert.Single(planEvents
            .Where(e => e.Type == "tool_result" && e.Tool?.ToolName == "save_plan")
            .Select(e => e.Tool!));
        var planPath = JsonElement.Parse(savePlanRecord.ArgumentsJson).GetProperty("path").GetString();
        Assert.NotNull(planPath);
        Assert.StartsWith("plans/plan-", planPath, StringComparison.Ordinal);
        var fullPlanPath = Path.Combine(workspace, planPath!.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(fullPlanPath));
        var planMarkdown = await File.ReadAllTextAsync(fullPlanPath);
        Assert.Contains("Status: Draft - awaiting approval", planMarkdown);
        Assert.Contains("AuthService", planMarkdown);
        Assert.Contains("- [ ] Add a Feature class", planMarkdown);
        Assert.Contains(
            "AuthServicePolicyMarker",
            string.Join("\n", scriptedLlm.Requests[0].Messages.Select(m => m.Content)));

        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"src/Feature.cs\",\"content\":\"public class Feature { public void Run() {} }\"}");
        scriptedLlm.EnqueueText("All tasks in the approved Markdown plan are implemented and verified. [[PLAN_COMPLETE]]");

        var buildEvents = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            SessionId: "sess-plan-build",
            UserPrompt: $"Build selected plan {planPath}",
            ModeId: "agent",
            ProviderId: "local-lmstudio",
            ModelId: "mock-model",
            WorkspacePath: workspace,
            ApprovedPlanPath: planPath)))
        {
            buildEvents.Add(evt);
        }

        Assert.True(File.Exists(Path.Combine(workspace, "src", "Feature.cs")));
        Assert.Contains(
            "Implementation Plan",
            scriptedLlm.Requests.Last().Messages[0].Content);
        Assert.Contains(
            "Add a Feature class",
            scriptedLlm.Requests.Last().Messages[0].Content);
        var completedPlan = await File.ReadAllTextAsync(fullPlanPath);
        Assert.Contains("Status: Complete", completedPlan);
        Assert.Contains("- [x] Add a Feature class", completedPlan);
        Assert.Contains("- [x] Run the listed verification steps", completedPlan);
        Assert.Contains(buildEvents, e => e.Type == "tool_result" && e.Tool?.ToolName == "update_plan" && e.Tool.Success);
        Assert.Equal(AgentTaskStatus.Completed, jobManager.GetJobs().First(j => j.SessionId == "sess-plan-build").Status);
    }

    [Fact]
    public async Task SearchManyInWorkspace_RunsSinglePass_And_ReadFilePaginatesLargeFiles_And_MultitaskScoresComplexity()
    {
        var wsService = _provider.GetRequiredService<IWorkspaceService>();
        var broker = _provider.GetRequiredService<IToolBroker>();
        var modeSvc = _provider.GetRequiredService<IModePolicyService>();

        var workspace = Path.Combine(_tempDir, "ws_perf");
        Directory.CreateDirectory(workspace);
        await File.WriteAllTextAsync(Path.Combine(workspace, "AuthService.cs"), "public class AuthService {}");
        await File.WriteAllTextAsync(Path.Combine(workspace, "TokenStore.cs"), "public class TokenStore {}");

        var bigContent = string.Join("\n", Enumerable.Range(1, 1000).Select(i => $"// Line {i}"));
        await File.WriteAllTextAsync(Path.Combine(workspace, "BigFile.cs"), bigContent);

        // 1. Multi-query single-pass search finds both symbols
        var hits = await wsService.SearchManyInWorkspaceAsync(workspace, new[] { "AuthService", "TokenStore" }, maxResults: 10);
        Assert.Contains(hits, h => h.RelativePath == "AuthService.cs");
        Assert.Contains(hits, h => h.RelativePath == "TokenStore.cs");

        // 2. ReadFileTool paginates 1000-line file to 450 lines automatically
        var agentMode = await modeSvc.GetModeAsync("agent");
        var readRec = await broker.ExecuteToolAsync(
            new LlmToolCall("r1", "read_file", "{\"path\":\"BigFile.cs\"}"),
            new ToolExecutionContext(workspace, agentMode, new AppSettings { ActiveWorkspacePath = workspace }));
        Assert.True(readRec.Success);
        Assert.Contains("Showing lines 1-450 of 1000", readRec.ResultContent);

        // 3. Structural Multitask Complexity Scorer
        Assert.False(EsCode.Application.Services.AgentOrchestrator.ShouldSpawnMultitaskSubAgents(
            "Lütfen bu ekrandaki butonun arka plan rengini biraz daha açık mavi tonuna çevirip kenarlarını yuvarlatır mısın",
            workspace));
        Assert.True(EsCode.Application.Services.AgentOrchestrator.ShouldSpawnMultitaskSubAgents(
            "1. Refactor backend API AuthService.cs, 2. update database TokenStore.cs, and add unit tests",
            workspace));
    }

    [Fact]
    public async Task ToolLoopGuard_ExtendsProductiveMultiFileBuilds_And_BreaksInfiniteLoops()
    {
        var workspace = Path.Combine(_tempDir, "ws_loop_guard");
        Directory.CreateDirectory(workspace);

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "loop-guard.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        var scriptedLlm = new ScriptedMockLlmClient();
        services.AddSingleton<ILlmClient>(scriptedLlm);
        services.AddSingleton<ILlmClientFactory>(new SingleMockClientFactory(scriptedLlm));

        using var sp = services.BuildServiceProvider();
        var settingsSvc = sp.GetRequiredService<ISettingsService>();
        await settingsSvc.SaveSettingsAsync(new AppSettings
        {
            ActiveWorkspacePath = workspace,
            MaxToolIterations = 4 // Tiny initial ceiling — must dynamically extend while productive!
        });

        var orchestrator = sp.GetRequiredService<IAgentOrchestrator>();
        var jobMgr = sp.GetRequiredService<IMultiAgentManager>();

        // 1. Productive 10-step multi-file build MUST NOT stop at iteration 4!
        for (int i = 1; i <= 10; i++)
        {
            scriptedLlm.EnqueueToolCall("write_file", $"{{\"path\":\"src/Module{i}.cs\",\"content\":\"public class Module{i} {{}}\"}}");
        }
        scriptedLlm.EnqueueText("Completed all 10 modules cleanly.");

        var okEvents = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            "sess-productive-10", "Create 10 modules", "agent", "local-lmstudio", "mock-model", workspace)))
        {
            okEvents.Add(evt);
        }

        Assert.True(File.Exists(Path.Combine(workspace, "src", "Module10.cs")));
        Assert.Equal(AgentTaskStatus.Completed, jobMgr.GetJobs().First(j => j.SessionId == "sess-productive-10").Status);

        // 2. Stuck infinite loop (exact same read_file call 3 times) MUST break immediately!
        scriptedLlm.EnqueueToolCall("read_file", "{\"path\":\"src/Module1.cs\"}");
        scriptedLlm.EnqueueToolCall("read_file", "{\"path\":\"src/Module1.cs\"}");
        scriptedLlm.EnqueueToolCall("read_file", "{\"path\":\"src/Module1.cs\"}");
        scriptedLlm.EnqueueToolCall("read_file", "{\"path\":\"src/Module1.cs\"}");

        var loopEvents = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            "sess-stuck-loop", "Inspect module", "agent", "local-lmstudio", "mock-model", workspace)))
        {
            loopEvents.Add(evt);
        }

        var stuckJob = jobMgr.GetJobs().First(j => j.SessionId == "sess-stuck-loop");
        Assert.Equal(AgentTaskStatus.Paused, stuckJob.Status);
        Assert.Contains("döngü koruması", string.Join("", loopEvents.Where(e => e.Type == "delta").Select(e => e.Text)));
    }

    [Fact]
    public async Task ApprovedPlanExecution_BlocksWritingSecondPlan_AutoContinuesMidPhasePauses_WithoutMagicToken()
    {
        var workspace = Path.Combine(_tempDir, "ws_no_double_approval");
        Directory.CreateDirectory(workspace);

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "no-double-approval.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        var scriptedLlm = new ScriptedMockLlmClient();
        services.AddSingleton<ILlmClient>(scriptedLlm);
        services.AddSingleton<ILlmClientFactory>(new SingleMockClientFactory(scriptedLlm));

        using var sp = services.BuildServiceProvider();
        var orchestrator = sp.GetRequiredService<IAgentOrchestrator>();
        var jobMgr = sp.GetRequiredService<IMultiAgentManager>();

        // Step A: Plan mode response includes hallucinated "Plan saved under plans/jira_clone.md. Please approve..."
        scriptedLlm.EnqueueText("""
# Jira Clone Architecture Plan

## Phase 1
- [ ] Create `apps/api/main.ts`
## Phase 2
- [ ] Create `apps/web/page.tsx` and `apps/web/board.tsx`

Plan saved under `plans/jira_clone_architecture.md`. Please approve to begin Phase 1.
""");

        var planEvts = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            "sess-jira", "Design Jira app", "plan", "local-lmstudio", "mock-model", workspace)))
        {
            planEvts.Add(evt);
        }

        var savePlan = Assert.Single(planEvts.Where(e => e.Type == "tool_result" && e.Tool?.ToolName == "save_plan").Select(e => e.Tool!));
        var planPath = JsonElement.Parse(savePlan.ArgumentsJson).GetProperty("path").GetString()!;
        var savedMd = await File.ReadAllTextAsync(Path.Combine(workspace, planPath.Replace('/', Path.DirectorySeparatorChar)));
        Assert.DoesNotContain("jira_clone_architecture.md", savedMd);
        Assert.DoesNotContain("Please approve to begin Phase 1", savedMd);

        // Step B: Build Plan execution:
        // 1) Model mistakenly tries to write `plans/jira_clone_architecture.md` -> blocked by Plan Guard!
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"plans/jira_clone_architecture.md\",\"content\":\"# Duplicate plan\"}");
        // 2) Model writes Phase 1 file
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"apps/api/main.ts\",\"content\":\"export function bootstrap() { return true; }\"}");
        // 3) Model prematurely stops after Phase 1 asking user to continue!
        scriptedLlm.EnqueueText("Phase 1 done.\nRemaining tasks include:\n1. Phase 2 Frontend.\nPlease let me know when you would like me to continue!");
        // 4) Orchestrator auto-continues -> Model batch-writes Phase 2 files + root manifests & finishes WITHOUT [[PLAN_COMPLETE]]!
        scriptedLlm.EnqueueToolCall("batch_write_files", "{\"files\":[{\"path\":\"package.json\",\"content\":\"{\\\"name\\\":\\\"jira-clone\\\",\\\"version\\\":\\\"1.0.0\\\"}\"},{\"path\":\"tsconfig.json\",\"content\":\"{\\\"compilerOptions\\\":{\\\"strict\\\":true}}\"},{\"path\":\"apps/web/page.tsx\",\"content\":\"export const Page = () => 1;\"},{\"path\":\"apps/web/board.tsx\",\"content\":\"export const Board = () => 2;\"}]}");
        scriptedLlm.EnqueueText("All phases of the Jira application are now completely implemented.");

        var buildEvts = new List<AgentStreamEvent>();
        await foreach (var evt in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            SessionId: "sess-jira",
            UserPrompt: $"Build plan {planPath}",
            ModeId: "agent",
            ProviderId: "local-lmstudio",
            ModelId: "mock-model",
            WorkspacePath: workspace,
            ActiveFilePath: planPath, // Even when open as active tab, must be deduplicated!
            ApprovedPlanPath: planPath)))
        {
            buildEvts.Add(evt);
        }

        Assert.False(File.Exists(Path.Combine(workspace, "plans", "jira_clone_architecture.md")));
        Assert.True(File.Exists(Path.Combine(workspace, "apps", "api", "main.ts")));
        Assert.True(File.Exists(Path.Combine(workspace, "apps", "web", "page.tsx")));
        Assert.True(File.Exists(Path.Combine(workspace, "apps", "web", "board.tsx")));

        var updatedPlanMd = await File.ReadAllTextAsync(Path.Combine(workspace, planPath.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Contains("Status: Complete", updatedPlanMd);
        Assert.Equal(AgentTaskStatus.Completed, jobMgr.GetJobs().First(j => j.SessionId == "sess-jira" && j.ModeId == "agent").Status);
    }

    [Fact]
    public async Task BatchWriteFiles_ParameterAliases_And_IndentationTolerantMultiEdit_Succeed()
    {
        var broker = _provider.GetRequiredService<IToolBroker>();
        var modeSvc = _provider.GetRequiredService<IModePolicyService>();
        var workspace = Path.Combine(_tempDir, "ws_efficiency_tools");
        Directory.CreateDirectory(workspace);

        var agentMode = await modeSvc.GetModeAsync("agent");
        var ctx = new ToolExecutionContext(workspace, agentMode, new AppSettings { ActiveWorkspacePath = workspace });

        // 1. Parameter alias tolerance (`file_path` + `code` instead of `path` + `content`)
        var aliasWrite = await broker.ExecuteToolAsync(
            new LlmToolCall("a1", "write_file", "{\"file_path\":\"src/App.js\",\"code\":\"function greet() {\\n    const msg = 'hi';\\n    return msg;\\n}\\nfunction bye() {\\n    return 'bye';\\n}\"}"),
            ctx);
        Assert.True(aliasWrite.Success);
        Assert.True(File.Exists(Path.Combine(workspace, "src", "App.js")));

        // 2. Multi-hunk edit_file with different leading indentation (`  const msg` vs `    const msg`)
        var multiEdit = await broker.ExecuteToolAsync(
            new LlmToolCall("a2", "edit_file", "{\"path\":\"src/App.js\",\"edits\":[{\"old_str\":\"  const msg = 'hi';\\n  return msg;\",\"new_str\":\"    const msg = 'hello world';\\n    return msg;\"},{\"target\":\"return 'bye';\",\"replacement\":\"return 'goodbye';\"}]}"),
            ctx);
        Assert.True(multiEdit.Success);
        var editedJs = await File.ReadAllTextAsync(Path.Combine(workspace, "src", "App.js"));
        Assert.Contains("hello world", editedJs);
        Assert.Contains("goodbye", editedJs);
    }

    [Fact]
    public async Task Verifier_DetectsMissingProjectManifests_And_UndeclaredNpmDependencies_InOrphanReactProjects()
    {
        var verifier = _provider.GetRequiredService<ICodeVerificationService>();
        var workspace = Path.Combine(_tempDir, "ws_orphan_nextjs");
        Directory.CreateDirectory(workspace);

        var settings = new AppSettings
        {
            ActiveWorkspacePath = workspace,
            AllowAgentTerminal = false, // Pure manifest + dependency static verification
            ApplyChangesImmediatelyWithCheckpoint = true
        };

        // 1. Orphan Next.js TSX file WITHOUT package.json or tsconfig.json MUST FAIL verification!
        var orphanTsx = new PendingDiffChange
        {
            WorkspacePath = workspace,
            RelativePath = "src/app/page.tsx",
            ProposedContent = "import { Kanban } from 'lucide-react';\nexport default function Page() { return <div>Board</div>; }"
        };

        var res1 = await verifier.VerifyChangesAsync(workspace, new[] { orphanTsx }, settings);
        Assert.False(res1.Passed);
        Assert.Contains("MISSING MANIFESTS", res1.Summary);
        Assert.Contains("package.json", res1.Summary);
        Assert.Contains("tsconfig.json", res1.Summary);

        // 2. Adding package.json + tsconfig.json WITHOUT declaring `lucide-react` MUST FAIL with MISSING NPM DEPENDENCIES!
        var incompletePkg = new PendingDiffChange
        {
            WorkspacePath = workspace,
            RelativePath = "package.json",
            ProposedContent = "{\"name\":\"jira-ui\",\"version\":\"0.1.0\",\"dependencies\":{\"next\":\"15.0.0\",\"react\":\"19.0.0\"}}"
        };
        var tsConfig = new PendingDiffChange
        {
            WorkspacePath = workspace,
            RelativePath = "tsconfig.json",
            ProposedContent = "{\"compilerOptions\":{\"jsx\":\"preserve\",\"strict\":true}}"
        };

        var res2 = await verifier.VerifyChangesAsync(workspace, new[] { orphanTsx, incompletePkg, tsConfig }, settings);
        Assert.False(res2.Passed);
        Assert.Contains("MISSING NPM DEPENDENCIES", res2.Summary);
        Assert.Contains("lucide-react", res2.Summary);

        // 3. Declaring `lucide-react` in package.json PASSES verification!
        var completePkg = new PendingDiffChange
        {
            WorkspacePath = workspace,
            RelativePath = "package.json",
            ProposedContent = "{\"name\":\"jira-ui\",\"version\":\"0.1.0\",\"dependencies\":{\"next\":\"15.0.0\",\"react\":\"19.0.0\",\"lucide-react\":\"0.460.0\"}}"
        };

        var res3 = await verifier.VerifyChangesAsync(workspace, new[] { orphanTsx, completePkg, tsConfig }, settings);
        Assert.True(res3.Passed);
    }

    [Fact]
    public async Task TerminalApprovalGate_EnforcesAskAutoBuildAutoAllPolicies_And_LiveSessionApprovalResolution()
    {
        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "term-approval.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        using var sp = services.BuildServiceProvider();

        var approvalSvc = sp.GetRequiredService<ITerminalApprovalService>();
        var settingsSvc = sp.GetRequiredService<ISettingsService>();
        var broker = sp.GetRequiredService<IToolBroker>();
        var modeSvc = sp.GetRequiredService<IModePolicyService>();

        var workspace = Path.Combine(_tempDir, "ws_term_approval");
        Directory.CreateDirectory(workspace);
        var agentMode = await modeSvc.GetModeAsync("agent");

        // 1. Policy matrix verification: "ask" vs "auto_build" vs "auto_all" vs CommandAllowlist
        var askSettings = new AppSettings { ActiveWorkspacePath = workspace, TerminalApprovalPolicy = "ask" };
        Assert.False(approvalSvc.RequiresApproval("pwd", askSettings)); // Provably harmless never needs approval
        Assert.True(approvalSvc.RequiresApproval("git status", askSettings)); // issue #52: .git/config can make git run commands
        Assert.True(approvalSvc.RequiresApproval("npm install", askSettings));
        Assert.True(approvalSvc.RequiresApproval("dotnet build", askSettings));

        var autoBuildSettings = new AppSettings { ActiveWorkspacePath = workspace, TerminalApprovalPolicy = "auto_build" };
        Assert.False(approvalSvc.RequiresApproval("dotnet build --nologo", autoBuildSettings));
        // npm scripts are judged by their body; without a working directory to read package.json from, they ask.
        Assert.True(approvalSvc.RequiresApproval("npm run build", autoBuildSettings));
        Assert.False(approvalSvc.RequiresApproval("dotnet test", autoBuildSettings));
        Assert.True(approvalSvc.RequiresApproval("npm install", autoBuildSettings)); // Mutating install still asks!

        var allowlistSettings = new AppSettings
        {
            ActiveWorkspacePath = workspace,
            TerminalApprovalPolicy = "ask",
            CommandAllowlist = new List<string> { "npm install" }
        };
        Assert.False(approvalSvc.RequiresApproval("npm install --no-audit", allowlistSettings));

        var autoAllSettings = new AppSettings { ActiveWorkspacePath = workspace, TerminalApprovalPolicy = "auto_all" };
        // Issue #52: auto_all no longer skips commands that are not provably safe; the exact entry points stay free.
        Assert.True(approvalSvc.RequiresApproval("npm install", autoAllSettings));
        Assert.False(approvalSvc.RequiresApproval("dotnet test", autoAllSettings));
        Assert.True(approvalSvc.RequiresApproval("rm -rf src", autoAllSettings));

        // 2. Live interactive approval flow via RunTerminalTool: Reject blocks, ApproveAndAllowAlways runs & updates settings!
        await settingsSvc.SaveSettingsAsync(askSettings);
        const string sessionId = "sess-live-term-1";

        PendingTerminalApprovalDto? capturedPrompt = null;
        TerminalApprovalDecision nextDecision = TerminalApprovalDecision.Reject;

        using var sub = approvalSvc.RegisterSessionListener(sessionId, prompt =>
        {
            capturedPrompt = prompt;
            approvalSvc.ResolveApproval(prompt.ApprovalId, nextDecision);
        });

        // "echo a; echo b" runs unchanged in PowerShell (Windows) and /bin/sh (macOS/Linux). The ';' matters:
        // a bare "echo ..." is classified read-only and would skip the approval gate this test exercises.
        var rejectedCall = await broker.ExecuteToolAsync(
            new LlmToolCall("t1", "run_terminal", "{\"command\":\"echo install-step; echo done\"}"),
            new ToolExecutionContext(workspace, agentMode, askSettings, sessionId));
        Assert.NotNull(capturedPrompt);
        Assert.False(rejectedCall.Success);
        Assert.Contains("User declined terminal command", rejectedCall.ResultContent);

        nextDecision = TerminalApprovalDecision.ApproveAndAllowAlways;
        var approvedCall = await broker.ExecuteToolAsync(
            new LlmToolCall("t2", "run_terminal", "{\"command\":\"echo build-verified; echo done\"}"),
            new ToolExecutionContext(workspace, agentMode, askSettings, sessionId));
        Assert.True(approvedCall.Success);
        Assert.Contains("build-verified", approvedCall.ResultContent);

        var persistedSettings = await settingsSvc.GetSettingsAsync();
        Assert.Equal("auto_all", persistedSettings.TerminalApprovalPolicy);
    }

    [Fact]
    public async Task ApprovedPlanExecution_ChecksPlannedDeliverableFiles_And_PromptsBeforeCompletingIfMissing()
    {
        var workspace = Path.Combine(_tempDir, "ws_planned_deliverables");
        Directory.CreateDirectory(Path.Combine(workspace, "plans"));

        var planRelPath = "plans/plan-kanban.md";
        await File.WriteAllTextAsync(
            Path.Combine(workspace, "plans", "plan-kanban.md"),
            """
            # Kanban Implementation Plan

            Status: Draft - awaiting approval

            ## Tasks
            - [ ] Create `index.html` entry page
            - [ ] Create `modal.js` issue detail modal script
            """);

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_tempDir, "deliverables.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        var scriptedLlm = new ScriptedMockLlmClient();
        services.AddSingleton<ILlmClient>(scriptedLlm);
        services.AddSingleton<ILlmClientFactory>(new SingleMockClientFactory(scriptedLlm));

        using var sp = services.BuildServiceProvider();
        var settingsSvc = sp.GetRequiredService<ISettingsService>();
        await settingsSvc.SaveSettingsAsync(new AppSettings
        {
            ActiveWorkspacePath = workspace,
            AllowAgentTerminal = false
        });

        var orchestrator = sp.GetRequiredService<IAgentOrchestrator>();

        // 1. Model writes `index.html` and tries to stop while `modal.js` from `- [ ] Create modal.js` is STILL MISSING!
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"index.html\",\"content\":\"<!DOCTYPE html><html><body><h1>Kanban</h1><script src='modal.js'></script></body></html>\"}");
        scriptedLlm.EnqueueText("Kanban board is ready!");
        // 2. Orchestrator detects missing planned deliverable `modal.js` and prompts model -> model creates `modal.js`!
        scriptedLlm.EnqueueToolCall("write_file", "{\"path\":\"modal.js\",\"content\":\"function openIssueModal() { return true; }\"}");
        scriptedLlm.EnqueueText("Created modal.js as well. All planned deliverables are now complete.");

        await foreach (var _ in orchestrator.RunChatTurnAsync(new ChatTurnRequest(
            SessionId: "sess-deliverables",
            UserPrompt: "Build plan",
            ModeId: "agent",
            ProviderId: "local-lmstudio",
            ModelId: "mock-model",
            WorkspacePath: workspace,
            ApprovedPlanPath: planRelPath)))
        {
        }

        Assert.True(File.Exists(Path.Combine(workspace, "index.html")));
        Assert.True(File.Exists(Path.Combine(workspace, "modal.js")));
        var finalPlan = await File.ReadAllTextAsync(Path.Combine(workspace, "plans", "plan-kanban.md"));
        Assert.Contains("Status: Complete", finalPlan);
    }

    private sealed class SingleMockClientFactory : ILlmClientFactory
    {
        private readonly ILlmClient _client;
        public SingleMockClientFactory(ILlmClient client) => _client = client;
        public ILlmClient CreateClient(LlmProviderKind kind) => _client;
    }

    private sealed class ScriptedMockLlmClient : ILlmClient
    {
        private readonly Queue<LlmStreamChunk> _script = new();
        public List<LlmCompletionRequest> Requests { get; } = new();
        public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

        public void EnqueueToolCall(string name, string argsJson) =>
            _script.Enqueue(new LlmStreamChunk(CompletedToolCall: new LlmToolCall(Guid.NewGuid().ToString("N")[..8], name, argsJson), PromptTokens: 50, CompletionTokens: 25));

        public void EnqueueText(string text) =>
            _script.Enqueue(new LlmStreamChunk(ContentDelta: text, PromptTokens: 50, CompletionTokens: 15));

        public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
            LlmCompletionRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            Requests.Add(request);
            await Task.Yield();
            if (_script.TryDequeue(out var next))
            {
                yield return next;
            }
            else
            {
                yield return new LlmStreamChunk(ContentDelta: "Done.", PromptTokens: 10, CompletionTokens: 5);
            }
        }

        public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new List<LlmModelInfo>());

        public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
            Task.FromResult((true, "Mock OK", 1L));
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup lock
        }
    }
}
