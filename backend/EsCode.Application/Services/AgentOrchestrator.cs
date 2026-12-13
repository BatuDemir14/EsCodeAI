using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Services;

public sealed class AgentOrchestrator : IAgentOrchestrator
{
    private const int HardMaxToolIterationsCeiling = 120;

    private readonly ISettingsService _settingsService;
    private readonly IModePolicyService _modePolicyService;
    private readonly ILlmClientFactory _llmClientFactory;
    private readonly IToolBroker _toolBroker;
    private readonly IContextEngine _contextEngine;
    private readonly IChatRepository _chatRepository;
    private readonly IRulesSkillsService _rulesSkillsService;
    private readonly IMultiAgentManager _multiAgentManager;
    private readonly IGitService _gitService;
    private readonly IWorkspaceService _workspaceService;
    private readonly ICodeVerificationService _codeVerificationService;
    private readonly IAuditRepository _auditRepository;

    private static readonly Regex FallbackToolRegex = new(
        @"<tool_call>\s*(\{[\s\S]*?\})\s*</tool_call>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PlanningKeywordRegex = new(
        @"[A-Za-zÇĞİÖŞÜçğıöşü_][A-Za-z0-9ÇĞİÖŞÜçğıöşü_]{2,}",
        RegexOptions.Compiled);

    private static readonly Regex HallucinatedPlanFooterRegex = new(
        @"(?im)^\s*(?:\*\*)?(?:Plan(?:ı|ımız)?\s+(?:saved|kaydedildi)|Plan\s+saved\s+under|Please\s+approve\s+to\s+begin|Başlamak\s+için\s+onay).*$",
        RegexOptions.Compiled);

    private static readonly Regex PrematurePauseRegex = new(
        @"(?is)(Remaining\s+tasks\s+include|Please\s+let\s+me\s+know\s+when\s+you\s+would\s+like\s+me\s+to\s+continue|Shall\s+I\s+(?:proceed|continue)|Would\s+you\s+like\s+me\s+to\s+(?:continue|proceed)|Please\s+approve\s+to\s+(?:begin|continue|proceed)|Başlamak\s+için\s+onay\s+vermeniz|Devam\s+etmemi\s+ister\s+misiniz|onay\s+verirseniz\s+devam|sonraki\s+faza\s+geçmek\s+için\s+onay)",
        RegexOptions.Compiled);

    private static readonly Regex PlanContinuationIntentRegex = new(
        @"(?i)\b(tamamla|uygula|devam|fazları|planı|build|implement|continue|proceed|complete\s+all|execute\s+plan)\b",
        RegexOptions.Compiled);

    public AgentOrchestrator(
        ISettingsService settingsService,
        IModePolicyService modePolicyService,
        ILlmClientFactory llmClientFactory,
        IToolBroker toolBroker,
        IContextEngine contextEngine,
        IChatRepository chatRepository,
        IRulesSkillsService rulesSkillsService,
        IMultiAgentManager multiAgentManager,
        IGitService gitService,
        IWorkspaceService workspaceService,
        ICodeVerificationService codeVerificationService,
        IAuditRepository auditRepository)
    {
        _settingsService = settingsService;
        _modePolicyService = modePolicyService;
        _llmClientFactory = llmClientFactory;
        _toolBroker = toolBroker;
        _contextEngine = contextEngine;
        _chatRepository = chatRepository;
        _rulesSkillsService = rulesSkillsService;
        _multiAgentManager = multiAgentManager;
        _gitService = gitService;
        _workspaceService = workspaceService;
        _codeVerificationService = codeVerificationService;
        _auditRepository = auditRepository;
    }

    public async IAsyncEnumerable<AgentStreamEvent> RunChatTurnAsync(
        ChatTurnRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var turnStopwatch = Stopwatch.StartNew();
        var stageSw = Stopwatch.StartNew();

        var settings = await _settingsService.GetSettingsAsync(ct);
        var userPromptText = request.UserPrompt ?? string.Empty;
        var workspace = !string.IsNullOrWhiteSpace(request.WorkspacePath)
            ? request.WorkspacePath
            : settings.ActiveWorkspacePath;

        var mode = await _modePolicyService.GetModeAsync(request.ModeId, ct);

        var (provider, apiKey, modelId) = await ResolveProviderAndModelAsync(
            request.ProviderId ?? mode.PreferredProviderId,
            request.ModelId ?? mode.PreferredModelId,
            settings,
            ct);

        var (availableInputBudget, maxOutputTokens) = ResolveTokenBudgets(provider, modelId, settings);

        var session = await _chatRepository.GetSessionAsync(request.SessionId, ct);
        if (session is null)
        {
            session = new ChatSession
            {
                Id = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId,
                Title = BuildTitle(userPromptText),
                WorkspacePath = workspace,
                ActiveModeId = mode.Id,
                ProviderId = provider.Id,
                ModelId = modelId
            };
            await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        }
        else
        {
            session.ActiveModeId = mode.Id;
            session.ProviderId = provider.Id;
            session.ModelId = modelId;
            if (!string.IsNullOrWhiteSpace(workspace))
            {
                session.WorkspacePath = workspace;
            }
            if (session.Title == "New Chat" && !string.IsNullOrWhiteSpace(userPromptText))
            {
                session.Title = BuildTitle(userPromptText);
            }
            session.UpdatedAtUtc = DateTime.UtcNow;
            await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        }

        // Resolve explicit ApprovedPlanPath OR auto-resume an unfinished plan from this session when user says "Tüm fazları tamamla" / "Devam et"
        string? approvedPlanPath = request.ApprovedPlanPath;
        string? approvedPlanContent = request.PlanToExecute;

        if (mode.Id.Equals("agent", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(approvedPlanPath) &&
            string.IsNullOrWhiteSpace(approvedPlanContent) &&
            !string.IsNullOrWhiteSpace(workspace) &&
            PlanContinuationIntentRegex.IsMatch(request.UserPrompt ?? string.Empty))
        {
            approvedPlanPath = await PlanExecutionService.TryFindUnfinishedSessionPlanPathAsync(session, workspace, _workspaceService, ct);
        }

        var isApprovedPlanExecution = mode.Id.Equals("agent", StringComparison.OrdinalIgnoreCase)
                                      && (!string.IsNullOrWhiteSpace(approvedPlanPath)
                                          || !string.IsNullOrWhiteSpace(approvedPlanContent))
                                      && !string.IsNullOrWhiteSpace(workspace);

        if (isApprovedPlanExecution && !string.IsNullOrWhiteSpace(approvedPlanPath))
        {
            var normalizedPlanPath = approvedPlanPath.Replace('\\', '/');
            if (!normalizedPlanPath.StartsWith("plans/", StringComparison.OrdinalIgnoreCase) ||
                normalizedPlanPath.Split('/').Any(segment => segment is ".." or ".") ||
                !approvedPlanPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Approved plan must be a Markdown file inside the workspace plans/ folder.");
            }
            approvedPlanContent = await _workspaceService.ReadFileAsync(workspace, approvedPlanPath, ct);
            approvedPlanPath = normalizedPlanPath;
        }

        yield return new AgentStreamEvent("session", Text: session.Id);
        long setupMs = stageSw.ElapsedMilliseconds;

        // Deduplicate active editor file if it is the exact same plan file already injected as APPROVED PLAN!
        bool activeFileIsSameAsApprovedPlan =
            isApprovedPlanExecution &&
            !string.IsNullOrWhiteSpace(approvedPlanPath) &&
            !string.IsNullOrWhiteSpace(request.ActiveFilePath) &&
            string.Equals(
                request.ActiveFilePath.Replace('\\', '/').TrimStart('/'),
                approvedPlanPath,
                StringComparison.OrdinalIgnoreCase);

        var ctxSw = Stopwatch.StartNew();
        if (!string.IsNullOrWhiteSpace(workspace) && Directory.Exists(workspace))
        {
            AiWorkspaceService.EnsureInitializedAndRefreshIndex(workspace);
        }
        int contextBudgetTokens = Math.Max(1000, (int)(availableInputBudget * (mode.ModeType == AgentModeType.Plan ? 0.52 : 0.35)));
        var (enrichedContext, resolvedRefs) = await _contextEngine.BuildContextAsync(
            workspace,
            request.UserPrompt ?? string.Empty,
            activeFileIsSameAsApprovedPlan ? null : request.ActiveFilePath,
            activeFileIsSameAsApprovedPlan ? null : request.ActiveFileContent,
            activeFileIsSameAsApprovedPlan ? null : request.SelectedCode,
            request.AttachedFiles,
            contextBudgetTokens,
            ct);

        if (mode.ModeType == AgentModeType.Plan)
        {
            int remainingPlanCtxBudget = Math.Max(600, contextBudgetTokens - _contextEngine.EstimateTokens(enrichedContext));
            var planningContext = await BuildPlanningDiscoveryContextAsync(
                workspace,
                userPromptText,
                remainingPlanCtxBudget,
                ct);
            if (!string.IsNullOrWhiteSpace(planningContext))
            {
                enrichedContext = string.Join("\n\n", new[] { enrichedContext, planningContext }.Where(x => !string.IsNullOrWhiteSpace(x)));
            }
        }
        ctxSw.Stop();
        long contextBuildMs = ctxSw.ElapsedMilliseconds;

        var userMessage = new ChatMessage
        {
            SessionId = session.Id,
            Role = "user",
            Content = userPromptText,
            ModeId = mode.Id,
            ModelId = modelId,
            ContextReferences = resolvedRefs,
            CreatedAtUtc = DateTime.UtcNow
        };
        session.Messages.Add(userMessage);
        bool userMessagePersisted = false;
        bool assistantMessagePersisted = false;

        var systemPrompt = await BuildFullSystemPromptAsync(mode, workspace, userPromptText, ct);
        if (isApprovedPlanExecution)
        {
            if (string.IsNullOrWhiteSpace(approvedPlanPath))
            {
                approvedPlanPath = $"plans/approved-plan-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.md";
                approvedPlanContent = $"# Approved Implementation Plan\n\nStatus: In progress\n\n{PlanExecutionService.CleanHallucinatedPlanLines(approvedPlanContent ?? string.Empty)}\n";
                await _workspaceService.WriteFileDirectAsync(workspace, approvedPlanPath, approvedPlanContent, ct);
            }
            else if (approvedPlanContent is not null)
            {
                approvedPlanContent = PlanExecutionService.SetPlanStatus(PlanExecutionService.CleanHallucinatedPlanLines(approvedPlanContent), "In progress");
                await _workspaceService.WriteFileDirectAsync(workspace, approvedPlanPath, approvedPlanContent, ct);
            }

            systemPrompt += $"""


APPROVED PLAN EXECUTION — USER APPROVAL ALREADY GRANTED (MANDATORY):
- THE USER HAS ALREADY APPROVED THIS PLAN. NEVER ask for approval again, NEVER write "Başlamak için onay vermeniz yeterlidir" or "Please approve to begin", and NEVER create or edit any file inside `plans/`!
- Immediately implement the actual application source code files described in the plan using `batch_write_files`, `write_file`, and `edit_file`.
- Batch related file creations together with `batch_write_files` for maximum speed and efficiency.
- Do NOT stop after Phase 1 or mid-plan asking the user to type "continue" — keep executing tool rounds until ALL phases and files in the plan are created and verified.
- EsCode automatically updates `{approvedPlanPath}` status to Complete once all code files are written and verified.

APPROVED PLAN TO IMPLEMENT ({approvedPlanPath}):
{_contextEngine.TruncateToTokenBudget(approvedPlanContent ?? string.Empty, Math.Max(2000, (int)(availableInputBudget * 0.28)))}
""";
        }

        var mainJob = _multiAgentManager.CreateJob(
            $"{mode.Name}: {BuildTitle(userPromptText)}",
            mode.Name,
            userPromptText,
            mode.Id,
            modelId,
            session.Id);
        var linkedCt = _multiAgentManager.GetJobToken(mainJob.Id, ct);
        yield return new AgentStreamEvent("subagent", SubAgent: mainJob);

        string multitaskSynthesisContext = string.Empty;
        if (mode.ModeType == AgentModeType.Multitask && ShouldSpawnMultitaskSubAgents(userPromptText, workspace))
        {
            await foreach (var subEvt in RunMultitaskPhaseAsync(
                mainJob, userPromptText, workspace, provider, apiKey, modelId, settings, linkedCt))
            {
                if (subEvt.Type == "multitask_internal_summary")
                {
                    multitaskSynthesisContext = subEvt.Text ?? string.Empty;
                }
                else
                {
                    yield return subEvt;
                }
            }
        }

        var llmMessages = await BuildConversationHistoryAsync(
            session,
            workspace,
            systemPrompt,
            enrichedContext,
            multitaskSynthesisContext,
            availableInputBudget,
            isApprovedPlanExecution,
            linkedCt);

        int initialMessageCount = llmMessages.Count;
        var modelProfile = ModelCapabilityService.ResolveProfile(provider, modelId);
        var permittedTools = modelProfile.SupportsTools
            ? _toolBroker.GetPermittedTools(mode, settings).ToList()
            : new List<LlmToolDefinition>();
        var llmClient = _llmClientFactory.CreateClient(provider.Kind);
        var loopGuard = new ToolLoopGuard();

        var fullAssistantText = new StringBuilder();
        var fullReasoningText = new StringBuilder();
        var executedTools = new List<ToolExecutionRecord>();
        var createdDiffs = new List<PendingDiffChange>();
        int totalPromptTokens = 0;
        int totalCompletionTokens = 0;
        long totalLlmMs = 0;
        long totalToolMs = 0;
        long totalVerifyMs = 0;
        string verificationOutcome = "not-run";

        bool retriedMissingWriteTool = false;
        bool pendingUnverifiedDiffs = false;
        int verificationFixCycles = 0;
        const int maxVerificationFixCycles = 4;
        bool lastVerificationFailed = false;
        bool budgetExhausted = false;
        bool stoppedByLoopGuard = false;
        bool wasCancelled = false;
        int planNoCodeWriteAttempts = 0;
        int prematurePauseContinuations = 0;
        int diffsCountAtLastContinuation = 0;
        int missingPlanDeliverableReminders = 0;

        int configuredMaxIterations = Math.Clamp(settings.MaxToolIterations, 4, 40);
        int maxIterations = isApprovedPlanExecution
            ? Math.Max(configuredMaxIterations, 40)
            : Math.Max(configuredMaxIterations, 18);
        bool approvedPlanCreated = isApprovedPlanExecution && approvedPlanPath is not null;
        string? generatedPlanPath = null;

        try
        {
        for (int iteration = 0; iteration < maxIterations; iteration++)
        {
            EnforceHardInputBudget(llmMessages, initialMessageCount, availableInputBudget);

            var turnContent = new StringBuilder();
            var turnReasoning = new StringBuilder();
            var turnToolCalls = new List<LlmToolCall>();
            string? streamError = null;
            int? turnPromptTok = null;
            int? turnCompletionTok = null;

            var completionReq = new LlmCompletionRequest(
                provider,
                apiKey,
                modelId,
                llmMessages,
                permittedTools.Count > 0 ? permittedTools : null,
                settings.DefaultTemperature,
                maxOutputTokens);

            var llmCallSw = Stopwatch.StartNew();
            var enumerator = llmClient.StreamChatAsync(completionReq, linkedCt).GetAsyncEnumerator(linkedCt);
            try
            {
                while (true)
                {
                    bool moved;
                    try
                    {
                        moved = await enumerator.MoveNextAsync();
                    }
                    catch (OperationCanceledException)
                    {
                        wasCancelled = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        streamError = ex.Message;
                        break;
                    }

                    if (!moved) break;
                    var chunk = enumerator.Current;

                    if (!string.IsNullOrEmpty(chunk.ReasoningDelta))
                    {
                        turnReasoning.Append(chunk.ReasoningDelta);
                        fullReasoningText.Append(chunk.ReasoningDelta);
                        yield return new AgentStreamEvent("reasoning", Text: chunk.ReasoningDelta);
                    }

                    if (!string.IsNullOrEmpty(chunk.ContentDelta))
                    {
                        turnContent.Append(chunk.ContentDelta);
                        var cleanChunk = chunk.ContentDelta
                            .Replace("[[PLAN_COMPLETE]]", string.Empty, StringComparison.Ordinal)
                            .Replace("[[PLAN_READY]]", string.Empty, StringComparison.Ordinal);
                        if (cleanChunk.Length > 0)
                        {
                            fullAssistantText.Append(cleanChunk);
                            yield return new AgentStreamEvent("delta", Text: cleanChunk);
                        }
                    }

                    if (chunk.CompletedToolCall is not null)
                    {
                        turnToolCalls.Add(chunk.CompletedToolCall);
                    }

                    if (chunk.PromptTokens.HasValue && chunk.PromptTokens.Value > 0)
                    {
                        turnPromptTok = chunk.PromptTokens.Value;
                    }
                    if (chunk.CompletionTokens.HasValue && chunk.CompletionTokens.Value > 0)
                    {
                        turnCompletionTok = chunk.CompletionTokens.Value;
                    }
                }
            }
            finally
            {
                llmCallSw.Stop();
                totalLlmMs += llmCallSw.ElapsedMilliseconds;
                await enumerator.DisposeAsync();
            }

            int resolvedPromptTok = turnPromptTok ?? EstimateMessagesTokens(llmMessages);
            int resolvedCompTok = turnCompletionTok ?? _contextEngine.EstimateTokens(
                turnReasoning.ToString() + turnContent.ToString() +
                string.Join("", turnToolCalls.Select(t => t.ArgumentsJson)));
            totalPromptTokens += resolvedPromptTok;
            totalCompletionTokens += resolvedCompTok;

            if (wasCancelled)
            {
                if (fullAssistantText.Length > 0 || executedTools.Count > 0)
                {
                    userMessagePersisted = await PersistTurnPairAsync(
                        userMessage,
                        userMessagePersisted,
                        new ChatMessage
                        {
                            SessionId = session.Id,
                            Role = "assistant",
                            Content = fullAssistantText.Length > 0
                                ? fullAssistantText + "\n\n*(İşlem kullanıcı tarafından durduruldu.)*"
                                : "*(İşlem kullanıcı tarafından durduruldu.)*",
                            ReasoningContent = fullReasoningText.Length > 0 ? fullReasoningText.ToString() : null,
                            ModeId = mode.Id,
                            ModelId = modelId,
                            ToolCalls = executedTools,
                            CreatedDiffs = createdDiffs,
                            PromptTokens = totalPromptTokens,
                            CompletionTokens = totalCompletionTokens,
                            DurationSeconds = Math.Max(1, (int)Math.Round(turnStopwatch.Elapsed.TotalSeconds)),
                            CreatedAtUtc = DateTime.UtcNow
                        });
                    assistantMessagePersisted = true;
                }

                _multiAgentManager.UpdateJob(mainJob.Id, j =>
                {
                    j.Status = AgentTaskStatus.Cancelled;
                    j.CompletedAtUtc = DateTime.UtcNow;
                });
                yield return new AgentStreamEvent("subagent", SubAgent: mainJob);
                yield break;
            }

            if (streamError is not null)
            {
                if (executedTools.Count > 0 || fullAssistantText.Length > 0)
                {
                    userMessagePersisted = await PersistTurnPairAsync(
                        userMessage,
                        userMessagePersisted,
                        new ChatMessage
                        {
                            SessionId = session.Id,
                            Role = "assistant",
                            Content = $"{fullAssistantText}\n\n*(Hata nedeniyle durdu: {streamError})*".Trim(),
                            ModeId = mode.Id,
                            ModelId = modelId,
                            ToolCalls = executedTools,
                            CreatedDiffs = createdDiffs,
                            PromptTokens = totalPromptTokens,
                            CompletionTokens = totalCompletionTokens,
                            DurationSeconds = Math.Max(1, (int)Math.Round(turnStopwatch.Elapsed.TotalSeconds)),
                            CreatedAtUtc = DateTime.UtcNow
                        });
                    assistantMessagePersisted = true;
                }

                _multiAgentManager.UpdateJob(mainJob.Id, j =>
                {
                    j.Status = AgentTaskStatus.Failed;
                    j.ResultSummary = streamError;
                    j.CompletedAtUtc = DateTime.UtcNow;
                    j.Logs.Add($"ERROR: {streamError}");
                });
                yield return new AgentStreamEvent("subagent", SubAgent: mainJob);
                yield return new AgentStreamEvent("error", Text: streamError);
                yield break;
            }

            if (turnToolCalls.Count == 0 && turnContent.Length > 0)
            {
                turnToolCalls.AddRange(ParseFallbackToolCalls(turnContent.ToString()));
            }

            // Self-correction 1: Model dumped raw code fence in Agent/Debug mode instead of calling write_file
            if (turnToolCalls.Count == 0 &&
                !retriedMissingWriteTool &&
                !string.IsNullOrWhiteSpace(workspace) &&
                mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
                settings.AllowAgentFileWrite &&
                createdDiffs.Count == 0 &&
                ContainsSubstantialCodeFence(turnContent.ToString()))
            {
                retriedMissingWriteTool = true;
                llmMessages.Add(new LlmChatMessage("assistant", turnContent.ToString()));
                llmMessages.Add(new LlmChatMessage(
                    "user",
                    "SYSTEM ENFORCEMENT: You outputted code inside chat markdown instead of writing it to the project workspace! Call `batch_write_files`, `write_file`, or `edit_file` RIGHT NOW to save the complete working file(s) in the workspace, then reply with a 2-sentence confirmation."));
                continue;
            }

            if (turnToolCalls.Count == 0)
            {
                var turnText = turnContent.ToString();

                // Self-correction 2: In Approved Plan Execution, model narrated or re-asked approval without writing any project code files yet!
                if (isApprovedPlanExecution &&
                    createdDiffs.Count == 0 &&
                    mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
                    settings.AllowAgentFileWrite)
                {
                    if (planNoCodeWriteAttempts < 2 && iteration + 1 < HardMaxToolIterationsCeiling)
                    {
                        planNoCodeWriteAttempts++;
                        if (iteration + 1 >= maxIterations) maxIterations = Math.Min(HardMaxToolIterationsCeiling, maxIterations + 10);

                        // Clear any mistaken "Please approve..." narration from chat buffer before continuing
                        fullAssistantText.Clear();
                        llmMessages.Add(new LlmChatMessage("assistant", " "));
                        llmMessages.Add(new LlmChatMessage(
                            "user",
                            "EXECUTION ENFORCEMENT: THE USER HAS ALREADY APPROVED THE PLAN. Do NOT summarize the plan, do NOT ask for approval, and do NOT write to `plans/`. Immediately call `batch_write_files`, `write_file`, or `edit_file` RIGHT NOW to create the actual project source code files!"));
                        continue;
                    }
                    else
                    {
                        budgetExhausted = true;
                        const string noToolsNote = "\n\n> ⚠️ **Plan duraklatıldı:** Model onaylanan plan için kaynak kod dosyası yazma aracı (`write_file` / `batch_write_files`) çağırmadı.";
                        fullAssistantText.Append(noToolsNote);
                        yield return new AgentStreamEvent("delta", Text: noToolsNote);
                        break;
                    }
                }

                // Self-correction 3: Model wrote Phase 1 files and paused mid-project saying "Remaining tasks include... Please let me know when to continue"
                if (mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
                    settings.AllowAgentFileWrite &&
                    createdDiffs.Count > diffsCountAtLastContinuation &&
                    prematurePauseContinuations < 4 &&
                    !loopGuard.IsStuck &&
                    !turnText.Contains("[[PLAN_COMPLETE]]", StringComparison.Ordinal) &&
                    PrematurePauseRegex.IsMatch(turnText) &&
                    iteration + 1 < HardMaxToolIterationsCeiling)
                {
                    prematurePauseContinuations++;
                    diffsCountAtLastContinuation = createdDiffs.Count;
                    if (iteration + 1 >= maxIterations)
                    {
                        maxIterations = Math.Min(HardMaxToolIterationsCeiling, maxIterations + 20);
                    }

                    llmMessages.Add(new LlmChatMessage("assistant", turnText));
                    llmMessages.Add(new LlmChatMessage(
                        "user",
                        "AUTONOMOUS CONTINUATION: Do NOT stop mid-project or ask the user for permission to continue! Immediately implement all remaining phases, modules, and files right now using `batch_write_files`, `write_file`, and `edit_file` until every deliverable is complete."));
                    continue;
                }

                // Self-correction 4: In Approved Plan Execution, verify all explicit deliverable file paths in unchecked `- [ ]` tasks exist before finishing
                if (isApprovedPlanExecution &&
                    !string.IsNullOrWhiteSpace(approvedPlanContent) &&
                    mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
                    settings.AllowAgentFileWrite &&
                    missingPlanDeliverableReminders < 2 &&
                    !loopGuard.IsStuck &&
                    iteration + 1 < HardMaxToolIterationsCeiling)
                {
                    var missingPlannedFiles = PlanExecutionService.FindMissingPlannedDeliverables(workspace, approvedPlanContent, createdDiffs);
                    if (missingPlannedFiles.Count > 0)
                    {
                        missingPlanDeliverableReminders++;
                        if (iteration + 1 >= maxIterations)
                        {
                            maxIterations = Math.Min(HardMaxToolIterationsCeiling, maxIterations + 15);
                        }

                        var missingList = string.Join(", ", missingPlannedFiles.Take(12).Select(f => $"`{f}`"));
                        llmMessages.Add(new LlmChatMessage("assistant", turnText));
                        llmMessages.Add(new LlmChatMessage(
                            "user",
                            $"INCOMPLETE PLAN DELIVERABLES: The approved plan explicitly lists deliverable file(s) that have NOT been created yet: {missingList}. Immediately create all missing planned files (plus any required root manifests like `package.json` / `tsconfig.json`) using `batch_write_files` or `write_file` before finishing!"));
                        continue;
                    }
                }

                // Post-Generation Code Verification & Multi-Cycle Re-Verification Loop
                if (pendingUnverifiedDiffs &&
                    createdDiffs.Count > 0 &&
                    mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles))
                {
                    var verifyCallId = "verify-" + Guid.NewGuid().ToString("N")[..8];
                    var verifyPending = new ToolExecutionRecord
                    {
                        CallId = verifyCallId,
                        ToolName = "verify_changes",
                        ArgumentsJson = JsonSerializer.Serialize(new
                        {
                            attempt = verificationFixCycles + 1,
                            files = createdDiffs.Select(d => d.RelativePath).ToArray()
                        })
                    };
                    yield return new AgentStreamEvent("tool_start", Tool: verifyPending);

                    var verifyResult = await _codeVerificationService.VerifyChangesAsync(
                        workspace, createdDiffs, settings, session.Id, linkedCt);
                    totalVerifyMs += verifyResult.DurationMs;
                    verificationOutcome = verifyResult.Executed
                        ? (verifyResult.Passed ? $"pass:{verifyResult.CheckerName}" : $"fail:{verifyResult.CheckerName}")
                        : $"deferred:{verifyResult.CheckerName}";

                    var verifyRecord = new ToolExecutionRecord
                    {
                        CallId = verifyCallId,
                        ToolName = "verify_changes",
                        ArgumentsJson = verifyPending.ArgumentsJson,
                        Allowed = true,
                        Success = verifyResult.Passed,
                        DurationMs = verifyResult.DurationMs,
                        ResultContent = verifyResult.Summary
                    };
                    executedTools.Add(verifyRecord);
                    yield return new AgentStreamEvent("tool_result", Tool: verifyRecord);

                    if (verifyResult.Passed)
                    {
                        pendingUnverifiedDiffs = false;
                        lastVerificationFailed = false;
                        if (!verifyResult.Executed && verifyResult.Summary.Contains("terminal approval", StringComparison.OrdinalIgnoreCase))
                        {
                            var skippedNotice = "\n\n> ⚠️ **Derleme/Test Doğrulaması Çalıştırılmadı:** Terminal onayı verilmediği için `npm run build` / `dotnet build` atlandı. Çalıştırmadan önce lütfen terminalden `npm run build` ile doğrulayın.";
                            fullAssistantText.Append(skippedNotice);
                            yield return new AgentStreamEvent("delta", Text: skippedNotice);
                        }
                        else
                        {
                            // If the model ended its final turn with empty/too-short text (leaving an earlier
                            // mid-turn phrase like "Hemen düzeltiyorum:" hanging), generate a crisp final delivery summary!
                            if (turnText.Trim().Length < 40 && createdDiffs.Count > 0)
                            {
                                var fileList = string.Join(", ", createdDiffs.Select(d => $"`{d.RelativePath}`").Distinct().Take(12));
                                llmMessages.Add(new LlmChatMessage(
                                    "user",
                                    $"ALL EDITS AND AUTOMATIC VERIFICATION SUCCEEDED ({verifyResult.Summary}). Modified files: {fileList}. Write a concise final delivery summary in the user's language stating: (1) what was fixed/built, (2) which build/test verification passed, and (3) how to run the project. Do NOT call any tools."));

                                var summaryReq = new LlmCompletionRequest(
                                    provider, apiKey, modelId, llmMessages, Tools: null, 0.2, 600);
                                var summaryAdded = new StringBuilder();
                                if (fullAssistantText.Length > 0)
                                {
                                    fullAssistantText.Append("\n\n");
                                    yield return new AgentStreamEvent("delta", Text: "\n\n");
                                }

                                await foreach (var ch in llmClient.StreamChatAsync(summaryReq, linkedCt))
                                {
                                    if (!string.IsNullOrEmpty(ch.ContentDelta))
                                    {
                                        summaryAdded.Append(ch.ContentDelta);
                                        fullAssistantText.Append(ch.ContentDelta);
                                        yield return new AgentStreamEvent("delta", Text: ch.ContentDelta);
                                    }
                                }

                                if (summaryAdded.Length == 0)
                                {
                                    var fallbackSummary = $"✅ **Tamamlandı ve Doğrulandı:** {createdDiffs.Count} dosya güncellendi ({fileList}). Doğrulama sonucu: {verifyResult.Summary}";
                                    fullAssistantText.Append(fallbackSummary);
                                    yield return new AgentStreamEvent("delta", Text: fallbackSummary);
                                }
                            }
                            else if (verifyResult.Executed)
                            {
                                var verifyBadge = $"\n\n✅ **Doğrulama Geçti:** {verifyResult.Summary}";
                                fullAssistantText.Append(verifyBadge);
                                yield return new AgentStreamEvent("delta", Text: verifyBadge);
                            }
                        }
                        break;
                    }

                    lastVerificationFailed = true;
                    if (verificationFixCycles < maxVerificationFixCycles && iteration + 1 < HardMaxToolIterationsCeiling)
                    {
                        verificationFixCycles++;
                        if (iteration + 1 >= maxIterations)
                        {
                            maxIterations = Math.Min(HardMaxToolIterationsCeiling, maxIterations + 8);
                        }
                        llmMessages.Add(new LlmChatMessage("assistant", turnText));
                        llmMessages.Add(new LlmChatMessage(
                            "user",
                            $"AUTOMATIC VERIFICATION FAILED (attempt {verificationFixCycles}/{maxVerificationFixCycles}, {verifyResult.CheckerName}):\n{verifyResult.Summary}\n\nFix the reported error(s) or missing project manifests/dependencies using `batch_write_files`, `write_file`, or `edit_file`. Your repaired changes will be re-verified automatically."));
                        continue;
                    }

                    var failWarning = $"\n\n> ⚠️ **Doğrulama hatası giderilemedi ({verifyResult.CheckerName}):** Otomatik kontrol başarısız oldu. Lütfen değişiklikleri inceleyin.";
                    fullAssistantText.Append(failWarning);
                    yield return new AgentStreamEvent("delta", Text: failWarning);
                }

                break;
            }

            llmMessages.Add(new LlmChatMessage(
                "assistant",
                turnContent.ToString(),
                ToolCalls: turnToolCalls));

            if (!userMessagePersisted)
            {
                await _chatRepository.AppendMessageAsync(userMessage, linkedCt);
                userMessagePersisted = true;
            }

            var toolContext = new ToolExecutionContext(workspace, mode, settings, session.Id);
            var toolBatches = PartitionIntoExecutionBatches(turnToolCalls);
            var iterationOutcomesForLoopGuard = new List<(string ToolName, string ArgumentsJson, bool Allowed, bool Success, string? ModifiedPath, string? ProposedSha256, string? ResultContent)>();

            foreach (var batch in toolBatches)
            {
                foreach (var call in batch)
                {
                    yield return new AgentStreamEvent("tool_start", Tool: new ToolExecutionRecord
                    {
                        CallId = call.Id,
                        ToolName = call.Name,
                        ArgumentsJson = call.ArgumentsJson
                    });
                }

                var batchSw = Stopwatch.StartNew();
                (ToolExecutionRecord Record, List<PendingDiffChange> Diffs)[] batchResults;
                if (batch.Count > 1)
                {
                    batchResults = await Task.WhenAll(
                        batch.Select(c => ExecuteToolWithPlanGuardAndDiffCaptureAsync(c, toolContext, isApprovedPlanExecution, approvedPlanPath, linkedCt)));
                }
                else
                {
                    batchResults = new[]
                    {
                        await ExecuteToolWithPlanGuardAndDiffCaptureAsync(batch[0], toolContext, isApprovedPlanExecution, approvedPlanPath, linkedCt)
                    };
                }
                batchSw.Stop();
                totalToolMs += batchSw.ElapsedMilliseconds;

                for (int idx = 0; idx < batch.Count; idx++)
                {
                    var call = batch[idx];
                    var (execRecord, diffsFromCall) = batchResults[idx];
                    executedTools.Add(execRecord);

                    _multiAgentManager.UpdateJob(mainJob.Id, j =>
                    {
                        j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Tool {call.Name} -> {(execRecord.Success ? "OK" : "ERR")} ({execRecord.DurationMs}ms)");
                        foreach (var df in diffsFromCall)
                        {
                            if (!j.ModifiedFiles.Contains(df.RelativePath))
                            {
                                j.ModifiedFiles.Add(df.RelativePath);
                            }
                        }
                    });

                    yield return new AgentStreamEvent("tool_result", Tool: execRecord);
                    foreach (var createdDiff in diffsFromCall)
                    {
                        var existingIdx = createdDiffs.FindIndex(d => d.Id == createdDiff.Id);
                        if (existingIdx >= 0) createdDiffs[existingIdx] = createdDiff;
                        else createdDiffs.Add(createdDiff);
                        pendingUnverifiedDiffs = true;
                        yield return new AgentStreamEvent("diff_created", Diff: createdDiff);
                    }

                    var firstDiff = diffsFromCall.FirstOrDefault();
                    iterationOutcomesForLoopGuard.Add((
                        call.Name,
                        call.ArgumentsJson,
                        execRecord.Allowed,
                        execRecord.Success,
                        firstDiff?.RelativePath,
                        firstDiff?.ProposedSha256,
                        execRecord.ResultContent));

                    llmMessages.Add(new LlmChatMessage(
                        "tool",
                        execRecord.ResultContent,
                        ToolCallId: call.Id,
                        Name: call.Name));
                }
            }

            // Evaluate Stuck / Infinite Loop Guard!
            loopGuard.RecordIterationCalls(iterationOutcomesForLoopGuard);
            if (loopGuard.IsStuck)
            {
                stoppedByLoopGuard = true;
                var stuckBanner = $"\n\n> 🛑 **{loopGuard.StuckReason}** Yapılan değişiklikler korunarak işlem güvenli şekilde durduruldu.";
                fullAssistantText.Append(stuckBanner);
                yield return new AgentStreamEvent("delta", Text: stuckBanner);
                break;
            }

            // Dynamic Productive Continuation: NEVER cut off an actively progressing Agent/Plan run at 10-18 turns!
            // Keep extending up to HardMaxToolIterationsCeiling (120) as long as ToolLoopGuard confirms genuine forward progress.
            if (iteration == maxIterations - 1)
            {
                if (loopGuard.HasRecentForwardProgress && maxIterations < HardMaxToolIterationsCeiling)
                {
                    maxIterations = Math.Min(HardMaxToolIterationsCeiling, maxIterations + 25);
                }
                else
                {
                    budgetExhausted = true;
                }
            }
        }

        if (budgetExhausted && !stoppedByLoopGuard)
        {
            llmMessages.Add(new LlmChatMessage(
                "user",
                "MAXIMUM SAFETY ROUND CEILING REACHED: Stop calling tools. Summarize concisely in 2-3 sentences what was completed and what remains."));

            var wrapUpReq = new LlmCompletionRequest(
                provider, apiKey, modelId, llmMessages, Tools: null, 0.2, 768);

            await foreach (var ch in llmClient.StreamChatAsync(wrapUpReq, linkedCt))
            {
                if (!string.IsNullOrEmpty(ch.ContentDelta))
                {
                    fullAssistantText.Append(ch.ContentDelta);
                    yield return new AgentStreamEvent("delta", Text: ch.ContentDelta);
                }
            }

            const string budgetNote = "\n\n> ⚠️ **Maksimum güvenlik tur sınırına ulaşıldı:** Kalan adımlar için devam butonunu kullanabilirsiniz.";
            fullAssistantText.Append(budgetNote);
            yield return new AgentStreamEvent("delta", Text: budgetNote);
        }

        // Save Plan Markdown cleanly in Plan Mode (stripping any hallucinated "Plan saved under..." / "Please approve..." lines!)
        if (mode.ModeType == AgentModeType.Plan &&
            !budgetExhausted &&
            !stoppedByLoopGuard &&
            !wasCancelled &&
            fullAssistantText.Length > 100 &&
            !string.IsNullOrWhiteSpace(workspace))
        {
            generatedPlanPath = $"plans/plan-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.md";
            var cleanedPlanBody = PlanExecutionService.CleanHallucinatedPlanLines(fullAssistantText.ToString());

            var planMarkdown = $"# Implementation Plan: {BuildTitle(userPromptText)}\n\n" +
                               $"Status: Draft - awaiting approval\n\n" +
                               $"- Request: {userPromptText.Trim()}\n" +
                               $"- Workspace: `{workspace}`\n" +
                               $"- Generated: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\n\n---\n\n" +
                               cleanedPlanBody +
                               "\n\n## Execution tracking\n\n- [ ] Complete the approved tasks\n- [ ] Run the listed verification steps\n- [ ] Review the final changes\n";

            await _workspaceService.WriteFileDirectAsync(workspace, generatedPlanPath, planMarkdown, linkedCt);
            var savePlanRecord = new ToolExecutionRecord
            {
                CallId = "save-plan-" + Guid.NewGuid().ToString("N")[..12],
                ToolName = "save_plan",
                ArgumentsJson = JsonSerializer.Serialize(new { path = generatedPlanPath }),
                Allowed = true,
                Success = true,
                DurationMs = 1,
                ResultContent = $"Plan saved to `{generatedPlanPath}`."
            };
            executedTools.Add(savePlanRecord);
            yield return new AgentStreamEvent("tool_start", Tool: savePlanRecord);
            yield return new AgentStreamEvent("tool_result", Tool: savePlanRecord);

            // Replace fullAssistantText with cleaned version + single authoritative plan file link!
            fullAssistantText.Clear();
            fullAssistantText.Append(cleanedPlanBody);
            var savedPathNotice = $"\n\nPlan dosyası: `{generatedPlanPath}`";
            fullAssistantText.Append(savedPathNotice);
            yield return new AgentStreamEvent("delta", Text: savedPathNotice);

            await _auditRepository.LogAsync(new AuditLogEntry
            {
                Category = "Planning",
                Action = "PlanCreated",
                ModeId = mode.Id,
                Allowed = true,
                Details = generatedPlanPath
            }, linkedCt);
        }

        // Mark Approved Plan Complete ONLY when actual source files were written, all planned deliverables exist, and no loop/budget/verify failure occurred
        if (isApprovedPlanExecution &&
            approvedPlanCreated &&
            createdDiffs.Count > 0 &&
            !budgetExhausted &&
            !stoppedByLoopGuard &&
            !lastVerificationFailed &&
            approvedPlanPath is not null &&
            approvedPlanContent is not null &&
            PlanExecutionService.FindMissingPlannedDeliverables(workspace, approvedPlanContent, createdDiffs).Count == 0)
        {
            var completedPlan = PlanExecutionService.SetPlanComplete(approvedPlanContent);
            await _workspaceService.WriteFileDirectAsync(workspace, approvedPlanPath, completedPlan, linkedCt);
            var completionRecord = new ToolExecutionRecord
            {
                CallId = "complete-plan-" + Guid.NewGuid().ToString("N")[..12],
                ToolName = "update_plan",
                ArgumentsJson = JsonSerializer.Serialize(new { path = approvedPlanPath, status = "Complete" }),
                Allowed = true,
                Success = true,
                DurationMs = 1,
                ResultContent = $"Plan marked complete: `{approvedPlanPath}`."
            };
            executedTools.Add(completionRecord);
            yield return new AgentStreamEvent("tool_start", Tool: completionRecord);
            yield return new AgentStreamEvent("tool_result", Tool: completionRecord);
            await _auditRepository.LogAsync(new AuditLogEntry
            {
                Category = "Planning",
                Action = "PlanCompleted",
                ModeId = mode.Id,
                Allowed = true,
                Details = approvedPlanPath
            }, linkedCt);
        }

        turnStopwatch.Stop();
        var assistantMsg = new ChatMessage
        {
            SessionId = session.Id,
            Role = "assistant",
            Content = fullAssistantText.ToString()
                .Replace("[[PLAN_COMPLETE]]", string.Empty, StringComparison.Ordinal)
                .Replace("[[PLAN_READY]]", string.Empty, StringComparison.Ordinal)
                .TrimEnd(),
            ReasoningContent = fullReasoningText.Length > 0 ? fullReasoningText.ToString() : null,
            ModeId = mode.Id,
            ModelId = modelId,
            ToolCalls = executedTools,
            CreatedDiffs = createdDiffs,
            PromptTokens = totalPromptTokens,
            CompletionTokens = totalCompletionTokens,
            DurationSeconds = Math.Max(1, (int)Math.Round(turnStopwatch.Elapsed.TotalSeconds)),
            CreatedAtUtc = DateTime.UtcNow
        };

        userMessagePersisted = await PersistTurnPairAsync(userMessage, userMessagePersisted, assistantMsg, CancellationToken.None);
        assistantMessagePersisted = true;

        var telemetryLine =
            $"setup={setupMs}ms ctx={contextBuildMs}ms llm={totalLlmMs}ms tools={totalToolMs}ms({executedTools.Count}) verify={verificationOutcome}({totalVerifyMs}ms,cycles={verificationFixCycles}) loopStuck={stoppedByLoopGuard} tok={totalPromptTokens}+{totalCompletionTokens}";

        var finalJobStatus = (budgetExhausted || stoppedByLoopGuard)
            ? AgentTaskStatus.Paused
            : (lastVerificationFailed ? AgentTaskStatus.WaitingForApproval : AgentTaskStatus.Completed);

        _multiAgentManager.UpdateJob(mainJob.Id, j =>
        {
            j.Status = finalJobStatus;
            j.TotalTokens = totalPromptTokens + totalCompletionTokens;
            j.CompletedAtUtc = DateTime.UtcNow;
            j.Logs.Add($"[Telemetry] {telemetryLine}");
            j.ResultSummary = stoppedByLoopGuard
                ? $"[Loop Stopped] {loopGuard.StuckReason}"
                : (budgetExhausted
                    ? "[Budget Reached] " + TruncateShort(assistantMsg.Content, 160)
                    : (lastVerificationFailed
                        ? "[Verification Failed] " + TruncateShort(assistantMsg.Content, 160)
                        : TruncateShort(assistantMsg.Content, 200)));
        });

        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "Telemetry",
            Action = stoppedByLoopGuard
                ? "TurnLoopGuardStopped"
                : (budgetExhausted
                    ? "TurnBudgetReached"
                    : (lastVerificationFailed ? "TurnUnverifiedChanges" : "TurnCompleted")),
            ModeId = mode.Id,
            Allowed = true,
            Details = telemetryLine
        }, CancellationToken.None);

        yield return new AgentStreamEvent("subagent", SubAgent: mainJob);
        yield return new AgentStreamEvent(
            "usage",
            PromptTokens: totalPromptTokens,
            CompletionTokens: totalCompletionTokens,
            MessageId: assistantMsg.Id);
        yield return new AgentStreamEvent("done", MessageId: assistantMsg.Id);
        }
        finally
        {
            // Guarantee no orphaned user message or lost tool/diff progress if stream/tool throws or disconnects mid-turn!
            if (userMessagePersisted && !assistantMessagePersisted)
            {
                try
                {
                    turnStopwatch.Stop();
                    var recoveryText = fullAssistantText.Length > 0
                        ? fullAssistantText.ToString().TrimEnd() + "\n\n*(İşlem beklenmedik şekilde kesildi; o ana kadar yapılan değişiklikler korundu.)*"
                        : "*(İşlem beklenmedik şekilde kesildi; o ana kadar yapılan araç işlemleri ve dosya değişiklikleri aşağıda korundu.)*";

                    await _chatRepository.AppendMessageAsync(new ChatMessage
                    {
                        SessionId = session.Id,
                        Role = "assistant",
                        Content = recoveryText,
                        ReasoningContent = fullReasoningText.Length > 0 ? fullReasoningText.ToString() : null,
                        ModeId = mode.Id,
                        ModelId = modelId,
                        ToolCalls = executedTools,
                        CreatedDiffs = createdDiffs,
                        PromptTokens = totalPromptTokens,
                        CompletionTokens = totalCompletionTokens,
                        DurationSeconds = Math.Max(1, (int)Math.Round(turnStopwatch.Elapsed.TotalSeconds)),
                        CreatedAtUtc = DateTime.UtcNow
                    }, CancellationToken.None);
                }
                catch
                {
                    // Never mask original exception inside finally
                }
            }
        }
    }

    private async Task<string?> TryFindUnfinishedSessionPlanPathAsync(
        ChatSession session,
        string workspace,
        CancellationToken ct)
    {
        for (int i = session.Messages.Count - 1; i >= 0; i--)
        {
            var msg = session.Messages[i];
            if (msg.ToolCalls is null) continue;

            foreach (var tc in msg.ToolCalls.AsEnumerable().Reverse())
            {
                if (tc.ToolName is not ("save_plan" or "update_plan") || !tc.Success) continue;
                try
                {
                    using var doc = JsonDocument.Parse(tc.ArgumentsJson);
                    if (doc.RootElement.TryGetProperty("path", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                    {
                        var candidate = pProp.GetString()?.Replace('\\', '/');
                        if (!string.IsNullOrWhiteSpace(candidate) && candidate.StartsWith("plans/", StringComparison.OrdinalIgnoreCase))
                        {
                            var content = await _workspaceService.ReadFileAsync(workspace, candidate, ct);
                            if (!Regex.IsMatch(content, @"(?im)^Status:\s*Complete\b"))
                            {
                                return candidate;
                            }
                            return null;
                        }
                    }
                }
                catch
                {
                    // Ignore missing/deleted plan file
                }
            }
        }
        return null;
    }

    private async Task<(ToolExecutionRecord Record, List<PendingDiffChange> Diffs)> ExecuteToolWithPlanGuardAndDiffCaptureAsync(
        LlmToolCall call,
        ToolExecutionContext context,
        bool isApprovedPlanExecution,
        string? approvedPlanPath,
        CancellationToken ct)
    {
        if (!ModelCapabilityService.TryValidateToolArgumentsJson(call.ArgumentsJson, out var jsonError))
        {
            return (new ToolExecutionRecord
            {
                CallId = call.Id,
                ToolName = call.Name,
                ArgumentsJson = call.ArgumentsJson,
                Allowed = false,
                Success = false,
                DurationMs = 1,
                ResultContent = $"Invalid tool arguments for '{call.Name}': {jsonError} Re-send valid JSON object arguments."
            }, new List<PendingDiffChange>());
        }

        // Hard Write-Guard: Prevent Agent from creating another plan file under `plans/` during Approved Plan Execution!
        if (isApprovedPlanExecution &&
            call.Name.Equals("write_file", StringComparison.OrdinalIgnoreCase) ||
            (isApprovedPlanExecution && call.Name.Equals("edit_file", StringComparison.OrdinalIgnoreCase)))
        {
            if (TargetsPlansFolder(call.ArgumentsJson))
            {
                return (new ToolExecutionRecord
                {
                    CallId = call.Id,
                    ToolName = call.Name,
                    ArgumentsJson = call.ArgumentsJson,
                    Allowed = false,
                    Success = false,
                    DurationMs = 1,
                    ResultContent = $"Plan Guard Blocked: The plan is ALREADY saved and approved at '{approvedPlanPath}'. Do NOT create or edit files inside 'plans/'! Immediately write the actual application source code files (e.g. package.json, src/..., etc.)!"
                }, new List<PendingDiffChange>());
            }
        }
        else if (isApprovedPlanExecution && call.Name.Equals("batch_write_files", StringComparison.OrdinalIgnoreCase))
        {
            if (AllBatchFilesTargetPlansFolder(call.ArgumentsJson))
            {
                return (new ToolExecutionRecord
                {
                    CallId = call.Id,
                    ToolName = call.Name,
                    ArgumentsJson = call.ArgumentsJson,
                    Allowed = false,
                    Success = false,
                    DurationMs = 1,
                    ResultContent = $"Plan Guard Blocked: Do NOT write plan files under 'plans/'! The plan at '{approvedPlanPath}' is ALREADY approved — write actual project source files now!"
                }, new List<PendingDiffChange>());
            }
        }

        var record = await _toolBroker.ExecuteToolAsync(call, context, ct);
        var diffs = new List<PendingDiffChange>();

        if (record.ResultContent.Contains("\"__diffs\":", StringComparison.Ordinal) ||
            record.ResultContent.Contains("\"__diff\":", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(record.ResultContent);
                if (doc.RootElement.TryGetProperty("__diffs", out var diffsElem) && diffsElem.ValueKind == JsonValueKind.Array)
                {
                    var parsedList = JsonSerializer.Deserialize<List<PendingDiffChange>>(diffsElem.GetRawText());
                    if (parsedList is not null) diffs.AddRange(parsedList);
                }
                else if (doc.RootElement.TryGetProperty("__diff", out var diffElem))
                {
                    var single = JsonSerializer.Deserialize<PendingDiffChange>(diffElem.GetRawText());
                    if (single is not null) diffs.Add(single);
                }

                if (doc.RootElement.TryGetProperty("message", out var msgElem))
                {
                    record.ResultContent = msgElem.GetString() ?? record.ResultContent;
                }
            }
            catch
            {
                // Keep raw tool output
            }
        }

        return (record, diffs);
    }

    private static bool TargetsPlansFolder(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name is "path" or "file_path" or "filePath" or "filename" or "file" &&
                    prop.Value.ValueKind == JsonValueKind.String)
                {
                    var p = (prop.Value.GetString() ?? string.Empty).Replace('\\', '/').TrimStart('.', '/');
                    if (p.StartsWith("plans/", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static bool AllBatchFilesTargetPlansFolder(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (!doc.RootElement.TryGetProperty("files", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return false;

            int total = 0, inPlans = 0;
            foreach (var item in arr.EnumerateArray())
            {
                total++;
                if (TargetsPlansFolder(item.GetRawText())) inPlans++;
            }
            return total > 0 && total == inPlans;
        }
        catch { }
        return false;
    }

    private static string CleanHallucinatedPlanLines(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var cleaned = raw
            .Replace("[[PLAN_READY]]", string.Empty, StringComparison.Ordinal)
            .Replace("[[PLAN_COMPLETE]]", string.Empty, StringComparison.Ordinal);
        cleaned = HallucinatedPlanFooterRegex.Replace(cleaned, string.Empty);
        return cleaned.Trim();
    }

    private List<List<LlmToolCall>> PartitionIntoExecutionBatches(List<LlmToolCall> calls)
    {
        var batches = new List<List<LlmToolCall>>();
        List<LlmToolCall>? currentParallelBatch = null;

        foreach (var call in calls)
        {
            if (_toolBroker.IsToolConcurrencySafe(call.Name))
            {
                currentParallelBatch ??= new List<LlmToolCall>();
                currentParallelBatch.Add(call);
            }
            else
            {
                if (currentParallelBatch is { Count: > 0 })
                {
                    batches.Add(currentParallelBatch);
                    currentParallelBatch = null;
                }
                batches.Add(new List<LlmToolCall> { call });
            }
        }

        if (currentParallelBatch is { Count: > 0 })
        {
            batches.Add(currentParallelBatch);
        }

        return batches;
    }

    public static bool ShouldSpawnMultitaskSubAgents(string userPrompt, string workspace)
    {
        if (string.IsNullOrWhiteSpace(workspace) || !Directory.Exists(workspace))
            return false;

        bool hasNonTrivialWorkspace =
            Directory.EnumerateFiles(workspace, "*", SearchOption.TopDirectoryOnly).Count() >= 2 ||
            Directory.EnumerateDirectories(workspace).Any(d => !Path.GetFileName(d).StartsWith('.'));
        if (!hasNonTrivialWorkspace) return false;

        var clean = (userPrompt ?? string.Empty).Trim();
        if (clean.Length < 20) return false;

        int score = 0;

        string[] archKeywords =
        {
            "backend", "frontend", "api", "database", "sqlite", "test", "unit test", "refactor",
            "mimari", "katman", "servis", "controller", "security", "güvenlik", "auth", "entegre", "migration"
        };
        int matchedScopes = archKeywords.Count(k => clean.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (matchedScopes >= 3) score += 3;
        else if (matchedScopes >= 2) score += 2;
        else if (matchedScopes == 1) score += 1;

        if (Regex.IsMatch(clean, @"(\b1\.|\b2\.|\n-\s|\n\*\s)"))
            score += 2;
        if (Regex.IsMatch(clean, @"\b(and also|hem\b.*\bhem|ayrıca|ve aynı zamanda|birlikte|parallel)\b", RegexOptions.IgnoreCase) ||
            clean.Count(c => c == ',') >= 2)
            score += 1;

        int fileMentions = Regex.Matches(clean, @"(@\w+|\.\b(cs|ts|tsx|js|py|sql|json)\b)", RegexOptions.IgnoreCase).Count;
        if (fileMentions >= 2) score += 2;

        return score >= 3;
    }

    private async IAsyncEnumerable<AgentStreamEvent> RunMultitaskPhaseAsync(
        AgentJob parentJob,
        string userPrompt,
        string workspace,
        LlmProviderConfig provider,
        string apiKey,
        string modelId,
        AppSettings settings,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var readMode = await _modePolicyService.GetModeAsync("plan", ct);
        var subSpecs = new[]
        {
            (Name: "Research Sub-Agent", Role: "Architecture & Codebase Explorer",
             Prompt: $"Inspect key workspace files relevant to this task (at most 2 tool calls total) and summarize architecture & constraints concisely:\n{userPrompt}"),
            (Name: "Design & Edge-Case Sub-Agent", Role: "SOLID Design & Test Strategist",
             Prompt: $"Outline a concise SOLID design, edge-case checklist, and verification plan for this task:\n{userPrompt}")
        };

        var subJobs = subSpecs
            .Take(Math.Clamp(settings.MaxParallelSubAgents, 1, 4))
            .Select(spec => _multiAgentManager.CreateJob(
                spec.Name, spec.Role, spec.Prompt, readMode.Id, modelId, parentJob.SessionId, parentJob.Id))
            .ToList();

        foreach (var sj in subJobs)
        {
            yield return new AgentStreamEvent("subagent", SubAgent: sj);
        }

        var llmClient = _llmClientFactory.CreateClient(provider.Kind);
        var readTools = _toolBroker.GetPermittedTools(readMode, settings).ToList();

        var tasks = subJobs.Select(async job =>
        {
            try
            {
                var msgs = new List<LlmChatMessage>
                {
                    new("system", "You are a fast parallel sub-agent in EsCode Multitask mode. Use at most 2 read tool calls total, then return a concise bullet brief."),
                    new("user", $"Workspace: {workspace}\nTask:\n{job.TaskPrompt}")
                };

                const int hardToolCallCap = 2;
                int executedCount = 0;
                var sb = new StringBuilder();

                for (int step = 0; step < 3; step++)
                {
                    var calls = new List<LlmToolCall>();
                    bool allowMoreTools = executedCount < hardToolCallCap;
                    var req = new LlmCompletionRequest(
                        provider, apiKey, modelId, msgs, allowMoreTools ? readTools : null, 0.2, 1200);

                    await foreach (var ch in llmClient.StreamChatAsync(req, ct))
                    {
                        if (!string.IsNullOrEmpty(ch.ContentDelta)) sb.Append(ch.ContentDelta);
                        if (ch.CompletedToolCall is not null) calls.Add(ch.CompletedToolCall);
                    }

                    if (!allowMoreTools || calls.Count == 0) break;

                    var permittedCalls = calls.Take(hardToolCallCap - executedCount).ToList();
                    msgs.Add(new LlmChatMessage("assistant", sb.ToString(), ToolCalls: permittedCalls));

                    var recs = await Task.WhenAll(permittedCalls.Select(c =>
                        _toolBroker.ExecuteToolAsync(c, new ToolExecutionContext(workspace, readMode, settings, parentJob.SessionId), ct)));

                    for (int i = 0; i < permittedCalls.Count; i++)
                    {
                        executedCount++;
                        var c = permittedCalls[i];
                        var rec = recs[i];
                        _multiAgentManager.UpdateJob(job.Id, j => j.Logs.Add($"Tool {c.Name} ({rec.DurationMs}ms)"));
                        msgs.Add(new LlmChatMessage("tool", _contextEngine.TruncateToTokenBudget(rec.ResultContent, 1500), ToolCallId: c.Id, Name: c.Name));
                    }
                    sb.Clear();
                }

                var summary = sb.ToString();
                _multiAgentManager.UpdateJob(job.Id, j =>
                {
                    j.Status = AgentTaskStatus.Completed;
                    j.CompletedAtUtc = DateTime.UtcNow;
                    j.ResultSummary = summary;
                });
                return $"### {job.Name} ({job.Role})\n{summary}";
            }
            catch (Exception ex)
            {
                _multiAgentManager.UpdateJob(job.Id, j =>
                {
                    j.Status = AgentTaskStatus.Failed;
                    j.CompletedAtUtc = DateTime.UtcNow;
                    j.ResultSummary = ex.Message;
                });
                return $"### {job.Name}\nSub-agent warning: {ex.Message}";
            }
        }).ToList();

        var results = await Task.WhenAll(tasks);
        foreach (var sj in subJobs)
        {
            yield return new AgentStreamEvent("subagent", SubAgent: sj);
        }

        yield return new AgentStreamEvent(
            "multitask_internal_summary",
            Text: string.Join("\n\n", results));
    }

    public async Task<InlineEditResponse> RunInlineEditAsync(InlineEditRequest request, CancellationToken ct = default)
    {
        try
        {
            var settings = await _settingsService.GetSettingsAsync(ct);
            var (provider, apiKey, modelId) = await ResolveProviderAndModelAsync(
                request.ProviderId, request.ModelId, settings, ct);
            var client = _llmClientFactory.CreateClient(provider.Kind);

            var messages = new List<LlmChatMessage>
            {
                new("system", """
You are EsCode Inline Code Editor (Ctrl+K).
Transform ONLY the selected code snippet according to the user's instruction while preserving indentation and compatibility with the surrounding file.
Return ONLY the replacement code inside a single triple-backtick code block, followed optionally by a one-sentence explanation after the closing fence.
"""),
                new("user", $"""
File: {request.RelativeFilePath}

Selected Code to Replace:
```
{request.SelectedCode}
```

Instruction:
{request.Instruction}
""")
            };

            var sb = new StringBuilder();
            var completionReq = new LlmCompletionRequest(provider, apiKey, modelId, messages, null, 0.15, 2048);
            await foreach (var chunk in client.StreamChatAsync(completionReq, ct))
            {
                if (!string.IsNullOrEmpty(chunk.ContentDelta))
                {
                    sb.Append(chunk.ContentDelta);
                }
            }

            var raw = sb.ToString().Trim();
            var (code, explanation) = ExtractCodeBlock(raw);
            return new InlineEditResponse(true, code, explanation);
        }
        catch (Exception ex)
        {
            return new InlineEditResponse(false, request.SelectedCode, string.Empty, ex.Message);
        }
    }

    public async Task<string> GenerateCommitMessageAsync(
        string workspaceRoot,
        string? providerId = null,
        string? modelId = null,
        CancellationToken ct = default)
    {
        var diff = await _gitService.GetDiffAsync(workspaceRoot, null, staged: true, ct);
        if (string.IsNullOrWhiteSpace(diff))
        {
            diff = await _gitService.GetDiffAsync(workspaceRoot, null, staged: false, ct);
        }
        if (string.IsNullOrWhiteSpace(diff))
        {
            var status = await _gitService.GetStatusAsync(workspaceRoot, ct);
            diff = "Changed files:\n" + string.Join("\n", status.Changes.Select(c => $"{c.DisplayStatus} {c.RelativePath}"));
        }
        diff = _contextEngine.TruncateToTokenBudget(diff, 1800);

        var settings = await _settingsService.GetSettingsAsync(ct);
        var (provider, apiKey, resolvedModel) = await ResolveProviderAndModelAsync(providerId, modelId, settings, ct);
        var client = _llmClientFactory.CreateClient(provider.Kind);

        var messages = new List<LlmChatMessage>
        {
            new("system", "Write a concise Conventional Commits git commit message (e.g. 'feat(api): add diff review endpoint') summarizing the changes. Output ONLY the commit message text without quotes or markdown fences."),
            new("user", diff)
        };

        var sb = new StringBuilder();
        await foreach (var chunk in client.StreamChatAsync(
            new LlmCompletionRequest(provider, apiKey, resolvedModel, messages, null, 0.2, 256), ct))
        {
            if (!string.IsNullOrEmpty(chunk.ContentDelta))
            {
                sb.Append(chunk.ContentDelta);
            }
        }

        var result = sb.ToString().Trim().Trim('`', '"', '\'');
        return string.IsNullOrWhiteSpace(result) ? "chore: update workspace files" : result;
    }

    private async Task<bool> PersistTurnPairAsync(
        ChatMessage userMsg,
        bool userPersisted,
        ChatMessage assistantMsg,
        CancellationToken ct = default)
    {
        if (!userPersisted)
        {
            await _chatRepository.AppendMessageAsync(userMsg, CancellationToken.None);
        }
        await _chatRepository.AppendMessageAsync(assistantMsg, CancellationToken.None);
        return true;
    }

    public static (int AvailableInputTokens, int MaxOutputTokens) CalculateTokenBudgets(
        int contextWindow,
        int? modelMaxOutputTokens,
        int userDesiredMaxTokens)
    {
        int window = contextWindow > 0 ? contextWindow : 32768;
        int modelCap = modelMaxOutputTokens is > 0
            ? modelMaxOutputTokens.Value
            : (userDesiredMaxTokens > 0 ? userDesiredMaxTokens : 4096);
        int desired = userDesiredMaxTokens > 0 ? userDesiredMaxTokens : modelCap;

        int maxWindowShareForOut = Math.Max(128, (int)(window * 0.40));
        int maxOut = Math.Min(Math.Min(desired, modelCap), maxWindowShareForOut);
        maxOut = Math.Clamp(maxOut, Math.Min(128, window / 4), Math.Max(128, window - 256));

        int safetyReserve = Math.Clamp((int)(window * 0.12), 128, 2048);
        int availableInput = Math.Max(256, window - maxOut - safetyReserve);

        if (availableInput + maxOut > window)
        {
            availableInput = Math.Max(128, window - maxOut);
        }

        return (availableInput, maxOut);
    }

    private (int AvailableInputTokens, int MaxOutputTokens) ResolveTokenBudgets(
        LlmProviderConfig provider,
        string modelId,
        AppSettings settings)
    {
        var modelInfo = provider.Models.FirstOrDefault(m =>
            string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

        return CalculateTokenBudgets(
            modelInfo?.ContextWindow ?? 32768,
            modelInfo?.MaxOutputTokens,
            settings.DefaultMaxTokens);
    }

    private void EnforceHardInputBudget(
        List<LlmChatMessage> messages,
        int protectedPrefixCount,
        int availableInputBudget)
    {
        int maxSingleToolTokens = Math.Max(400, (int)(availableInputBudget * 0.42));
        for (int i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m.Role == "tool")
            {
                int tok = _contextEngine.EstimateTokens(m.Content);
                if (tok > maxSingleToolTokens)
                {
                    messages[i] = m with { Content = _contextEngine.TruncateToTokenBudget(m.Content, maxSingleToolTokens) };
                }
            }
        }

        int currentTokens = EstimateMessagesTokens(messages);
        int softLimit = (int)(availableInputBudget * 0.85);
        if (currentTokens > softLimit)
        {
            int compactEnd = Math.Max(protectedPrefixCount, messages.Count - 2);
            for (int i = protectedPrefixCount; i < compactEnd && currentTokens > softLimit; i++)
            {
                var m = messages[i];
                if (m.Role == "tool" && m.Content.Length > 700)
                {
                    int before = _contextEngine.EstimateTokens(m.Content);
                    var compacted = _contextEngine.TruncateToTokenBudget(m.Content, 200);
                    messages[i] = m with { Content = compacted };
                    currentTokens -= Math.Max(0, before - _contextEngine.EstimateTokens(compacted));
                }
            }
        }

        currentTokens = EstimateMessagesTokens(messages);
        while (currentTokens > availableInputBudget && messages.Count > 2)
        {
            int removeIdx = -1;
            for (int i = 1; i < Math.Min(protectedPrefixCount - 1, messages.Count - 1); i++)
            {
                if (messages[i].Role is "user" or "assistant" or "system")
                {
                    removeIdx = i;
                    break;
                }
            }
            if (removeIdx < 0) break;
            currentTokens -= 6 + _contextEngine.EstimateTokens(messages[removeIdx].Content);
            messages.RemoveAt(removeIdx);
            protectedPrefixCount = Math.Max(1, protectedPrefixCount - 1);
        }

        currentTokens = EstimateMessagesTokens(messages);
        if (currentTokens > availableInputBudget && messages.Count >= 2)
        {
            int largestIdx = 1;
            int largestLen = messages[1].Content.Length;
            for (int i = 2; i < messages.Count; i++)
            {
                if (messages[i].Content.Length > largestLen)
                {
                    largestLen = messages[i].Content.Length;
                    largestIdx = i;
                }
            }
            int excess = currentTokens - availableInputBudget;
            int curMsgTok = _contextEngine.EstimateTokens(messages[largestIdx].Content);
            int targetTok = Math.Max(120, curMsgTok - excess - 32);
            messages[largestIdx] = messages[largestIdx] with
            {
                Content = _contextEngine.TruncateToTokenBudget(messages[largestIdx].Content, targetTok)
            };
        }
    }

    private int EstimateMessagesTokens(IEnumerable<LlmChatMessage> messages)
    {
        int sum = 0;
        foreach (var m in messages)
        {
            sum += 6 + _contextEngine.EstimateTokens(m.Content);
            if (m.ToolCalls is not null)
            {
                foreach (var tc in m.ToolCalls)
                {
                    sum += 10 + _contextEngine.EstimateTokens(tc.ArgumentsJson);
                }
            }
        }
        return sum;
    }

    private async Task<string> BuildFullSystemPromptAsync(
        ModeProfile mode,
        string workspace,
        string userPrompt,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine(mode.SystemPrompt.Trim());
        sb.AppendLine();
        sb.AppendLine($"Active Workspace Root: {(string.IsNullOrWhiteSpace(workspace) ? "(No workspace folder opened yet)" : workspace)}");
        sb.AppendLine($"Current Mode: {mode.Name} ({mode.Id})");
        sb.AppendLine("Always use relative file paths inside the workspace when calling file tools.");

        var rules = (await _rulesSkillsService.GetRulesAsync(ct)).Where(r => r.IsEnabled).ToList();
        if (rules.Count > 0)
        {
            sb.AppendLine("\n## Active Coding Rules");
            foreach (var rule in rules)
            {
                sb.AppendLine($"- **{rule.Name}** ({rule.Scope}): {rule.Content}");
            }
        }

        var skills = (await _rulesSkillsService.GetSkillsAsync(workspace, ct)).Where(s => s.IsEnabled).ToList();
        var invokedSkills = skills.Where(s =>
            !string.IsNullOrWhiteSpace(s.SlashCommand) &&
            userPrompt.Contains("/" + s.SlashCommand, StringComparison.OrdinalIgnoreCase)).ToList();

        if (invokedSkills.Count > 0)
        {
            sb.AppendLine("\n## Activated Skills (SKILL.md)");
            foreach (var skill in invokedSkills)
            {
                sb.AppendLine($"### /{skill.SlashCommand} - {skill.Name}");
                sb.AppendLine(skill.InstructionsMarkdown);
            }
        }

        return sb.ToString();
    }

    private static string SetPlanStatus(string markdown, string status)
    {
        var statusPattern = new Regex("(?im)^Status:\\s*.*$");
        if (statusPattern.IsMatch(markdown))
        {
            return statusPattern.Replace(markdown, $"Status: {status}", 1);
        }

        var content = markdown.TrimStart();
        var firstLineBreak = content.IndexOf('\n');
        return firstLineBreak >= 0
            ? content.Insert(firstLineBreak + 1, $"\nStatus: {status}\n")
            : $"{content}\n\nStatus: {status}\n";
    }

    private static string SetPlanComplete(string markdown)
    {
        var withoutOldTracking = Regex.Replace(
            markdown,
            @"(?ms)^## Execution tracking\s*\n.*$",
            string.Empty).TrimEnd();
        var checkedTasks = Regex.Replace(
            withoutOldTracking,
            @"(?m)^(\s*(?:[-*+]\s+|\d+[.)]\s+)\[)\s(\])",
            "$1x$2");
        return SetPlanStatus(checkedTasks, "Complete") +
               "\n\n## Execution tracking\n\n- [x] Complete the approved tasks\n- [x] Run the listed verification steps\n- [x] Review the final changes\n";
    }

    private async Task<string> BuildPlanningDiscoveryContextAsync(
        string workspace,
        string userPrompt,
        int maxTokens,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspace) || !Directory.Exists(workspace) || maxTokens < 300)
            return string.Empty;

        var output = new StringBuilder();
        int remaining = maxTokens;

        void AddSection(string title, string body, int sectionCap)
        {
            if (remaining <= 120 || string.IsNullOrWhiteSpace(body)) return;
            var clipped = _contextEngine.TruncateToTokenBudget(body, Math.Min(remaining, sectionCap));
            output.AppendLine($"\n### {title}\n{clipped}");
            remaining -= _contextEngine.EstimateTokens(clipped);
        }

        var paths = new List<string>();
        try
        {
            var root = await _workspaceService.GetWorkspaceTreeAsync(workspace, ct);
            void Collect(WorkspaceNode node)
            {
                if (!node.IsDirectory && !string.IsNullOrWhiteSpace(node.RelativePath)) paths.Add(node.RelativePath);
                foreach (var child in node.Children) Collect(child);
            }
            Collect(root);

            if (paths.Count == 0)
            {
                AddSection("Workspace inventory", "(Workspace is currently empty — design a clean greenfield structure)", 120);
                return output.ToString().Trim();
            }

            var treeLines = paths.Take(140).Select(p => $"- {p}").ToList();
            if (paths.Count > 140) treeLines.Add($"- … (+{paths.Count - 140} more files; use search_code or read_file if needed)");
            AddSection("Workspace inventory", string.Join("\n", treeLines), Math.Min(1200, remaining));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddSection("Workspace inventory", $"Could not enumerate tree: {ex.Message}", 200);
        }

        static int ReferencePriority(string path)
        {
            var name = Path.GetFileName(path);
            if (name.Equals("AGENTS.md", StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.Equals("README.md", StringComparison.OrdinalIgnoreCase)) return 1;
            if (name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)) return 2;
            if (name.Equals("package.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase) || name.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase)) return 3;
            return 10;
        }

        var referenceFiles = paths
            .Where(p => ReferencePriority(p) < 10)
            .OrderBy(ReferencePriority)
            .ThenBy(p => p.Length)
            .Take(4)
            .ToList();

        var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "with", "from", "that", "this", "into", "when", "where", "what", "how", "your", "project", "system", "feature",
            "bir", "ve", "ile", "için", "olan", "olarak", "yap", "yaz", "ekle", "düzelt", "oluştur", "proje", "sistem", "özellik", "gibi"
        };
        var queries = PlanningKeywordRegex.Matches(userPrompt ?? string.Empty)
            .Select(m => m.Value)
            .Where(x => x.Length >= 4 && !stopWords.Contains(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToArray();

        if (queries.Length > 0 && remaining > 400)
        {
            try
            {
                var hits = await _workspaceService.SearchManyInWorkspaceAsync(workspace, queries, maxResults: 18, ct);
                var targetedPaths = hits.Select(h => h.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Take(4);
                referenceFiles.AddRange(targetedPaths);
            }
            catch
            {
                // Non-fatal
            }
        }

        int fileBudget = Math.Min(2600, remaining);
        foreach (var path in referenceFiles.Distinct(StringComparer.OrdinalIgnoreCase).Take(6))
        {
            ct.ThrowIfCancellationRequested();
            if (fileBudget <= 200) break;
            try
            {
                var content = await _workspaceService.ReadFileAsync(workspace, path, ct);
                int perFileBudget = Math.Min(750, Math.Max(220, fileBudget / 3));
                var clipped = _contextEngine.TruncateToTokenBudget(content, perFileBudget);
                AddSection($"Reference file: {path}", clipped, perFileBudget);
                fileBudget -= _contextEngine.EstimateTokens(clipped);
            }
            catch
            {
                // Ignore oversized/missing file
            }
        }

        return output.ToString().Trim();
    }

    private async Task<List<LlmChatMessage>> BuildConversationHistoryAsync(
        ChatSession session,
        string workspace,
        string systemPrompt,
        string enrichedContext,
        string multitaskSynthesisContext,
        int availableInputBudget,
        bool isApprovedPlanExecution,
        CancellationToken ct)
    {
        int usedTokens = _contextEngine.EstimateTokens(systemPrompt)
                         + _contextEngine.EstimateTokens(enrichedContext)
                         + _contextEngine.EstimateTokens(multitaskSynthesisContext);

        var latestUser = session.Messages.LastOrDefault()?.Content ?? string.Empty;
        usedTokens += _contextEngine.EstimateTokens(latestUser) + 64;

        int remainingBudget = Math.Max(1200, availableInputBudget - usedTokens);
        int sessionFilesBudget = Math.Min(4000, remainingBudget / 2);
        int chatHistoryBudget = Math.Max(800, remainingBudget - sessionFilesBudget);

        var sessionTouchedFiles = new List<string>();
        var allPrior = session.Messages.Take(Math.Max(0, session.Messages.Count - 1)).ToList();
        foreach (var m in allPrior)
        {
            if (m.CreatedDiffs is { Count: > 0 })
            {
                foreach (var d in m.CreatedDiffs)
                {
                    sessionTouchedFiles.RemoveAll(x => string.Equals(x, d.RelativePath, StringComparison.OrdinalIgnoreCase));
                    sessionTouchedFiles.Add(d.RelativePath);
                }
            }
        }

        var selectedHistoryReversed = new List<LlmChatMessage>();
        int historyTokensUsed = 0;
        int omittedCount = 0;

        for (int i = allPrior.Count - 1; i >= 0; i--)
        {
            var m = allPrior[i];
            if (m.Role is not ("user" or "assistant")) continue;

            // When executing an approved plan, omit the verbose raw Plan-mode draft message from chat history
            // because the authoritative cleaned plan Markdown is ALREADY in the system prompt (saves thousands of tokens & prevents re-planning!).
            if (isApprovedPlanExecution && m.Role == "assistant" && string.Equals(m.ModeId, "plan", StringComparison.OrdinalIgnoreCase))
            {
                selectedHistoryReversed.Add(new LlmChatMessage("assistant", "[Drafted implementation plan; user approved execution.]"));
                historyTokensUsed += 16;
                continue;
            }

            string formatted = FormatPriorMessageForContext(m);
            int msgTokens = _contextEngine.EstimateTokens(formatted) + 8;

            if (historyTokensUsed + msgTokens > chatHistoryBudget && selectedHistoryReversed.Count >= 2)
            {
                omittedCount = i + 1;
                break;
            }

            selectedHistoryReversed.Add(new LlmChatMessage(m.Role, _contextEngine.TruncateToTokenBudget(formatted, 1800)));
            historyTokensUsed += Math.Min(msgTokens, 1800);
        }

        selectedHistoryReversed.Reverse();

        var list = new List<LlmChatMessage>
        {
            new("system", systemPrompt)
        };

        if (omittedCount > 0)
        {
            var touchedNote = sessionTouchedFiles.Count > 0
                ? $" Files modified earlier in session: {string.Join(", ", sessionTouchedFiles)}."
                : string.Empty;
            list.Add(new LlmChatMessage(
                "system",
                $"[Earlier conversation summary: {omittedCount} older message(s) compacted to fit token budget.{touchedNote}]"));
        }

        list.AddRange(selectedHistoryReversed);

        var finalUserPrompt = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(enrichedContext))
        {
            finalUserPrompt.AppendLine("<workspace_context>");
            finalUserPrompt.AppendLine(enrichedContext);
            finalUserPrompt.AppendLine("</workspace_context>");
            finalUserPrompt.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(workspace) && sessionTouchedFiles.Count > 0 && sessionFilesBudget > 300)
        {
            var recentSessionFiles = sessionTouchedFiles.TakeLast(3).ToList();
            var sessionMemorySb = new StringBuilder();
            int perFileBudget = Math.Max(400, sessionFilesBudget / recentSessionFiles.Count);

            foreach (var relPath in recentSessionFiles)
            {
                if (enrichedContext.Contains($"Active File Content ({relPath})", StringComparison.OrdinalIgnoreCase) ||
                    enrichedContext.Contains($"Referenced File: {relPath}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                try
                {
                    var diskContent = await _workspaceService.ReadFileAsync(workspace, relPath, ct);
                    var clipped = _contextEngine.TruncateToTokenBudget(diskContent, perFileBudget);
                    sessionMemorySb.AppendLine($"--- Current Workspace File from Session ({relPath}) ---");
                    sessionMemorySb.AppendLine(clipped);
                }
                catch
                {
                    // File deleted or reverted
                }
            }

            if (sessionMemorySb.Length > 0)
            {
                finalUserPrompt.AppendLine("<session_files_context>");
                finalUserPrompt.AppendLine(sessionMemorySb.ToString().Trim());
                finalUserPrompt.AppendLine("</session_files_context>");
                finalUserPrompt.AppendLine();
            }
        }

        if (!string.IsNullOrWhiteSpace(multitaskSynthesisContext))
        {
            finalUserPrompt.AppendLine("<parallel_subagents_report>");
            finalUserPrompt.AppendLine(_contextEngine.TruncateToTokenBudget(multitaskSynthesisContext, 2000));
            finalUserPrompt.AppendLine("</parallel_subagents_report>");
            finalUserPrompt.AppendLine();
        }
        finalUserPrompt.Append(latestUser);

        list.Add(new LlmChatMessage("user", finalUserPrompt.ToString()));
        return list;
    }

    private static string FormatPriorMessageForContext(ChatMessage m)
    {
        if (m.Role == "user") return m.Content ?? string.Empty;

        var sb = new StringBuilder(m.Content ?? string.Empty);
        if (m.CreatedDiffs is { Count: > 0 })
        {
            var diffSummary = string.Join(", ", m.CreatedDiffs.Select(d => $"{d.RelativePath} (+{d.AddedLines}/-{d.RemovedLines})"));
            sb.AppendLine($"\n[Files created/updated in this turn: {diffSummary}]");
        }
        else if (m.ToolCalls is { Count: > 0 })
        {
            var toolNames = string.Join(", ", m.ToolCalls.Select(t => t.ToolName).Distinct());
            sb.AppendLine($"\n[Tools executed in this turn: {toolNames}]");
        }
        return sb.ToString().Trim();
    }

    private async Task<(LlmProviderConfig Provider, string ApiKey, string ModelId)> ResolveProviderAndModelAsync(
        string? providerId,
        string? modelId,
        AppSettings settings,
        CancellationToken ct)
    {
        var providers = (await _settingsService.GetProvidersAsync(ct)).Where(p => p.IsEnabled).ToList();
        if (providers.Count == 0)
        {
            throw new InvalidOperationException("No enabled LLM providers configured. Add or enable a provider in Model Studio.");
        }

        LlmProviderConfig? provider = null;
        if (!string.IsNullOrWhiteSpace(providerId))
        {
            provider = providers.FirstOrDefault(p => p.Id == providerId);
        }
        if (provider is null && !string.IsNullOrWhiteSpace(modelId))
        {
            provider = providers.FirstOrDefault(p =>
                string.Equals(p.DefaultModel, modelId, StringComparison.OrdinalIgnoreCase) ||
                p.Models.Any(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase)));
        }
        provider ??= providers.FirstOrDefault(p => p.Id == settings.DefaultProviderId) ?? providers[0];

        var resolvedModel = !string.IsNullOrWhiteSpace(modelId)
            ? modelId!
            : (!string.IsNullOrWhiteSpace(provider.DefaultModel) ? provider.DefaultModel : settings.DefaultModelId);

        var apiKey = await _settingsService.GetDecryptedApiKeyAsync(provider.Id, ct);
        return (provider, apiKey, resolvedModel);
    }

    private static List<LlmToolCall> ParseFallbackToolCalls(string content)
    {
        var results = new List<LlmToolCall>();
        foreach (Match match in FallbackToolRegex.Matches(content))
        {
            try
            {
                using var doc = JsonDocument.Parse(match.Groups[1].Value);
                if (doc.RootElement.TryGetProperty("name", out var nameProp))
                {
                    var name = nameProp.GetString() ?? string.Empty;
                    var argsJson = doc.RootElement.TryGetProperty("arguments", out var argsProp)
                        ? (argsProp.ValueKind == JsonValueKind.String ? argsProp.GetString() ?? "{}" : argsProp.GetRawText())
                        : "{}";
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        results.Add(new LlmToolCall(Guid.NewGuid().ToString("N")[..12], name, argsJson));
                    }
                }
            }
            catch
            {
                // Ignore malformed block
            }
        }
        return results;
    }

    private static (string Code, string Explanation) ExtractCodeBlock(string text)
    {
        var fenceStart = text.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart < 0)
        {
            return (text, "Applied inline edit.");
        }

        var firstNewLine = text.IndexOf('\n', fenceStart);
        if (firstNewLine < 0)
        {
            return (text.Trim('`'), "Applied inline edit.");
        }

        var fenceEnd = text.IndexOf("```", firstNewLine + 1, StringComparison.Ordinal);
        if (fenceEnd < 0)
        {
            return (text[(firstNewLine + 1)..].TrimEnd(), "Applied inline edit.");
        }

        var code = text[(firstNewLine + 1)..fenceEnd].TrimEnd('\r', '\n');
        var explanation = text[(fenceEnd + 3)..].Trim();
        return (code, string.IsNullOrWhiteSpace(explanation) ? "Applied inline edit." : explanation);
    }

    private static bool ContainsSubstantialCodeFence(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int firstFence = text.IndexOf("```", StringComparison.Ordinal);
        if (firstFence < 0) return false;
        int secondFence = text.IndexOf("```", firstFence + 3, StringComparison.Ordinal);
        if (secondFence < 0)
        {
            return text.Length - firstFence > 220;
        }
        var snippet = text.Substring(firstFence, secondFence - firstFence);
        return snippet.Count(c => c == '\n') >= 5;
    }

    private static readonly HashSet<string> KnownTechTermsNotFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "next.js", "node.js", "vue.js", "react.js", "nest.js", "nestjs.js", "express.js",
        "socket.io", "three.js", "chart.js", "d3.js", "nuxt.js", "vite.js", "bun.js",
        "deno.js", "angular.js", "electron.js", "tailwind.css", "asp.net", "ado.net", "ef.core"
    };

    private static readonly HashSet<string> DeliverableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".json", ".css", ".scss", ".html",
        ".cs", ".csproj", ".sln", ".py", ".go", ".rs", ".java", ".kt", ".vue", ".svelte",
        ".astro", ".sql", ".prisma", ".graphql", ".yml", ".yaml", ".toml"
    };

    private static readonly Regex UncheckedPlanTaskLineRegex = new(
        @"^\s*[-*+]\s+\[\s\]\s+(.+)$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex BacktickedPathTokenRegex = new(
        @"`([A-Za-z0-9_./\\@-]+\.[A-Za-z0-9]{1,8})`",
        RegexOptions.Compiled);

    private static List<string> FindMissingPlannedDeliverables(
        string workspace,
        string planMarkdown,
        IReadOnlyList<PendingDiffChange> createdDiffs)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(workspace) || string.IsNullOrWhiteSpace(planMarkdown))
        {
            return missing;
        }

        // Ignore generic boilerplate section "## Execution tracking"
        var trackingHeadingIdx = planMarkdown.IndexOf("## Execution tracking", StringComparison.OrdinalIgnoreCase);
        var planBody = trackingHeadingIdx >= 0 ? planMarkdown[..trackingHeadingIdx] : planMarkdown;

        var diffPaths = new HashSet<string>(
            createdDiffs.Select(d => d.RelativePath.Replace('\\', '/').TrimStart('/')),
            StringComparer.OrdinalIgnoreCase);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match lineMatch in UncheckedPlanTaskLineRegex.Matches(planBody))
        {
            var taskText = lineMatch.Groups[1].Value;
            foreach (Match tokenMatch in BacktickedPathTokenRegex.Matches(taskText))
            {
                var raw = tokenMatch.Groups[1].Value.Replace('\\', '/').Trim();
                while (raw.StartsWith("./", StringComparison.Ordinal)) raw = raw[2..];
                raw = raw.TrimStart('/');

                if (string.IsNullOrWhiteSpace(raw) ||
                    raw.StartsWith("plans/", StringComparison.OrdinalIgnoreCase) ||
                    raw.StartsWith("node_modules/", StringComparison.OrdinalIgnoreCase) ||
                    raw.StartsWith(".git/", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("..", StringComparison.Ordinal) ||
                    raw.Contains(':', StringComparison.Ordinal) ||
                    raw.IndexOfAny(['*', '?', '<', '>', '|', ' ']) >= 0 ||
                    KnownTechTermsNotFiles.Contains(raw))
                {
                    continue;
                }

                var ext = Path.GetExtension(raw);
                if (string.IsNullOrWhiteSpace(ext) || !DeliverableExtensions.Contains(ext))
                {
                    continue;
                }

                // Skip version numbers like `v1.0` or `18.2`
                if (raw.All(c => char.IsDigit(c) || c is '.' or 'v' or 'V'))
                {
                    continue;
                }

                if (!seen.Add(raw))
                {
                    continue;
                }

                if (diffPaths.Contains(raw))
                {
                    continue;
                }

                var fullDiskPath = Path.Combine(workspace, raw.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullDiskPath))
                {
                    missing.Add(raw);
                }
            }
        }

        return missing;
    }

    private static string TruncateShort(string s, int max)
        => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "...";

    private static string BuildTitle(string prompt)
    {
        var clean = (prompt ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (string.IsNullOrWhiteSpace(clean)) return "New Chat";
        return clean.Length <= 44 ? clean : clean[..44] + "...";
    }
}
