using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services;

public sealed class AgentOrchestrator : IAgentOrchestrator
{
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
                Title = BuildTitle(request.UserPrompt),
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
            if (session.Title == "New Chat" && !string.IsNullOrWhiteSpace(request.UserPrompt))
            {
                session.Title = BuildTitle(request.UserPrompt);
            }
            session.UpdatedAtUtc = DateTime.UtcNow;
            await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        }

        yield return new AgentStreamEvent("session", Text: session.Id);
        long setupMs = stageSw.ElapsedMilliseconds;

        // Pure context build timer (isolated from settings/provider/session DB lookup)
        var ctxSw = Stopwatch.StartNew();
        int contextBudgetTokens = Math.Max(1000, (int)(availableInputBudget * 0.35));
        var (enrichedContext, resolvedRefs) = await _contextEngine.BuildContextAsync(
            workspace,
            request.UserPrompt,
            request.ActiveFilePath,
            request.ActiveFileContent,
            request.SelectedCode,
            request.AttachedFiles,
            contextBudgetTokens,
            ct);
        ctxSw.Stop();
        long contextBuildMs = ctxSw.ElapsedMilliseconds;

        var userMessage = new ChatMessage
        {
            SessionId = session.Id,
            Role = "user",
            Content = request.UserPrompt,
            ModeId = mode.Id,
            ModelId = modelId,
            ContextReferences = resolvedRefs,
            CreatedAtUtc = DateTime.UtcNow
        };
        session.Messages.Add(userMessage);
        bool userMessagePersisted = false;

        var systemPrompt = await BuildFullSystemPromptAsync(mode, workspace, request.UserPrompt, ct);
        var mainJob = _multiAgentManager.CreateJob(
            $"{mode.Name}: {BuildTitle(request.UserPrompt)}",
            mode.Name,
            request.UserPrompt,
            mode.Id,
            modelId,
            session.Id);
        var linkedCt = _multiAgentManager.GetJobToken(mainJob.Id, ct);
        yield return new AgentStreamEvent("subagent", SubAgent: mainJob);

        // Finding #7: Smart complexity & non-empty workspace gate for Multitask sub-agents
        string multitaskSynthesisContext = string.Empty;
        if (mode.ModeType == AgentModeType.Multitask && ShouldSpawnMultitaskSubAgents(request.UserPrompt, workspace))
        {
            await foreach (var subEvt in RunMultitaskPhaseAsync(
                mainJob, request.UserPrompt, workspace, provider, apiKey, modelId, settings, linkedCt))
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
            linkedCt);

        int initialMessageCount = llmMessages.Count; // Protected prefix for KV-cache reuse
        var permittedTools = _toolBroker.GetPermittedTools(mode, settings).ToList();
        var llmClient = _llmClientFactory.CreateClient(provider.Kind);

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
        const int maxVerificationFixCycles = 2;
        bool lastVerificationFailed = false;
        bool budgetExhausted = false;
        bool wasCancelled = false;

        int maxIterations = Math.Clamp(settings.MaxToolIterations, 2, 25);

        for (int iteration = 0; iteration < maxIterations; iteration++)
        {
            // Hard input token budget guard on EVERY iteration (including iteration 1 after large read_file!)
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
                        fullAssistantText.Append(chunk.ContentDelta);
                        yield return new AgentStreamEvent("delta", Text: chunk.ContentDelta);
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

            // Finding #10: Reliable token accounting with estimator fallback when a provider omits streaming usage
            int resolvedPromptTok = turnPromptTok ?? EstimateMessagesTokens(llmMessages);
            int resolvedCompTok = turnCompletionTok ?? _contextEngine.EstimateTokens(
                turnReasoning.ToString() + turnContent.ToString() +
                string.Join("", turnToolCalls.Select(t => t.ArgumentsJson)));
            totalPromptTokens += resolvedPromptTok;
            totalCompletionTokens += resolvedCompTok;

            // Cancellation Hygiene: don't leave orphaned user message without paired assistant state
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
                }

                _multiAgentManager.UpdateJob(mainJob.Id, j =>
                {
                    j.Status = AgentTaskStatus.Cancelled;
                    j.CompletedAtUtc = DateTime.UtcNow;
                });
                yield return new AgentStreamEvent("subagent", SubAgent: mainJob);
                yield break;
            }

            // Error Hygiene: persist paired error summary rather than leaving orphaned user message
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

            // Self-correction if model dumped raw code fence in Agent/Debug mode instead of calling write_file
            if (turnToolCalls.Count == 0 &&
                !retriedMissingWriteTool &&
                !string.IsNullOrWhiteSpace(workspace) &&
                mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
                settings.AllowAgentFileWrite &&
                executedTools.All(t => t.ToolName is not ("write_file" or "edit_file")) &&
                ContainsSubstantialCodeFence(turnContent.ToString()))
            {
                retriedMissingWriteTool = true;
                llmMessages.Add(new LlmChatMessage("assistant", turnContent.ToString()));
                llmMessages.Add(new LlmChatMessage(
                    "user",
                    "SYSTEM ENFORCEMENT: You outputted code inside chat markdown instead of writing it to the project workspace! Call `write_file` (or `edit_file`) RIGHT NOW to save the complete working file(s) in the workspace, then reply with a 2-sentence confirmation."));
                continue;
            }

            // Automatic Post-Generation Code Verification & Multi-Cycle Re-Verification Loop
            if (turnToolCalls.Count == 0)
            {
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
                        workspace, createdDiffs, settings, linkedCt);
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
                        break;
                    }

                    lastVerificationFailed = true;
                    if (verificationFixCycles < maxVerificationFixCycles && iteration + 1 < maxIterations)
                    {
                        verificationFixCycles++;
                        llmMessages.Add(new LlmChatMessage("assistant", turnContent.ToString()));
                        llmMessages.Add(new LlmChatMessage(
                            "user",
                            $"AUTOMATIC VERIFICATION FAILED (attempt {verificationFixCycles}/{maxVerificationFixCycles}, {verifyResult.CheckerName}):\n{verifyResult.Summary}\n\nFix the reported error(s) in the affected file(s) using `edit_file` or `write_file`. Your repaired changes will be re-verified automatically."));
                        continue;
                    }

                    // Verification repair cycles exhausted while still failing -> report explicitly!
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

            // Persist user message once we know turn is actively executing tools cleanly
            if (!userMessagePersisted)
            {
                await _chatRepository.AppendMessageAsync(userMessage, linkedCt);
                userMessagePersisted = true;
            }

            // Finding #8: Execute independent read-only tools in PARALLEL batches, mutating tools sequentially!
            var toolContext = new ToolExecutionContext(workspace, mode, settings, session.Id);
            var toolBatches = PartitionIntoExecutionBatches(turnToolCalls);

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
                (ToolExecutionRecord Record, PendingDiffChange? Diff)[] batchResults;
                if (batch.Count > 1)
                {
                    batchResults = await Task.WhenAll(
                        batch.Select(c => ExecuteToolWithDiffCaptureAsync(c, toolContext, linkedCt)));
                }
                else
                {
                    batchResults = new[] { await ExecuteToolWithDiffCaptureAsync(batch[0], toolContext, linkedCt) };
                }
                batchSw.Stop();
                totalToolMs += batchSw.ElapsedMilliseconds;

                for (int idx = 0; idx < batch.Count; idx++)
                {
                    var call = batch[idx];
                    var (execRecord, createdDiff) = batchResults[idx];
                    executedTools.Add(execRecord);

                    _multiAgentManager.UpdateJob(mainJob.Id, j =>
                    {
                        j.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Tool {call.Name} -> {(execRecord.Success ? "OK" : "ERR")} ({execRecord.DurationMs}ms)");
                        if (createdDiff is not null && !j.ModifiedFiles.Contains(createdDiff.RelativePath))
                        {
                            j.ModifiedFiles.Add(createdDiff.RelativePath);
                        }
                    });

                    yield return new AgentStreamEvent("tool_result", Tool: execRecord);
                    if (createdDiff is not null)
                    {
                        var existingIdx = createdDiffs.FindIndex(d => d.Id == createdDiff.Id);
                        if (existingIdx >= 0) createdDiffs[existingIdx] = createdDiff;
                        else createdDiffs.Add(createdDiff);
                        pendingUnverifiedDiffs = true;
                        yield return new AgentStreamEvent("diff_created", Diff: createdDiff);
                    }

                    llmMessages.Add(new LlmChatMessage(
                        "tool",
                        execRecord.ResultContent,
                        ToolCallId: call.Id,
                        Name: call.Name));
                }
            }

            // Finding #3: Detect reaching maxIterations while model was STILL requesting tools!
            if (iteration == maxIterations - 1)
            {
                budgetExhausted = true;
            }
        }

        // Finding #3: If tool-iteration budget ran out mid-task, run 1 concise tool-less wrap-up turn and DO NOT mark Completed!
        if (budgetExhausted)
        {
            llmMessages.Add(new LlmChatMessage(
                "user",
                "TOOL ITERATION BUDGET REACHED: Stop calling tools. Summarize clearly in 2-3 sentences what was completed so far and what remains if the user asks you to continue."));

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

            const string budgetNote = "\n\n> ⚠️ **Araç turu bütçesi doldu:** İşlem güvenlik/tur sınırına ulaştı. Kalan adımlar için *\"Devam et\"* yazabilirsiniz.";
            fullAssistantText.Append(budgetNote);
            yield return new AgentStreamEvent("delta", Text: budgetNote);
        }

        turnStopwatch.Stop();
        var assistantMsg = new ChatMessage
        {
            SessionId = session.Id,
            Role = "assistant",
            Content = fullAssistantText.ToString(),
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

        userMessagePersisted = await PersistTurnPairAsync(userMessage, userMessagePersisted, assistantMsg, linkedCt);

        var telemetryLine =
            $"setup={setupMs}ms ctx={contextBuildMs}ms llm={totalLlmMs}ms tools={totalToolMs}ms({executedTools.Count}) verify={verificationOutcome}({totalVerifyMs}ms,cycles={verificationFixCycles}) tok={totalPromptTokens}+{totalCompletionTokens}";

        var finalJobStatus = budgetExhausted
            ? AgentTaskStatus.Paused
            : (lastVerificationFailed ? AgentTaskStatus.WaitingForApproval : AgentTaskStatus.Completed);

        _multiAgentManager.UpdateJob(mainJob.Id, j =>
        {
            j.Status = finalJobStatus;
            j.TotalTokens = totalPromptTokens + totalCompletionTokens;
            j.CompletedAtUtc = DateTime.UtcNow;
            j.Logs.Add($"[Telemetry] {telemetryLine}");
            j.ResultSummary = budgetExhausted
                ? "[Budget Reached] " + TruncateShort(assistantMsg.Content, 160)
                : (lastVerificationFailed
                    ? "[Verification Failed] " + TruncateShort(assistantMsg.Content, 160)
                    : TruncateShort(assistantMsg.Content, 200));
        });

        await _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "Telemetry",
            Action = budgetExhausted
                ? "TurnBudgetReached"
                : (lastVerificationFailed ? "TurnUnverifiedChanges" : "TurnCompleted"),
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

        // Signal 1: Multi-layer / architectural scope keywords
        string[] archKeywords =
        {
            "backend", "frontend", "api", "database", "sqlite", "test", "unit test", "refactor",
            "mimari", "katman", "servis", "controller", "security", "güvenlik", "auth", "entegre", "migration"
        };
        int matchedScopes = archKeywords.Count(k => clean.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (matchedScopes >= 3) score += 3;
        else if (matchedScopes >= 2) score += 2;
        else if (matchedScopes == 1) score += 1;

        // Signal 2: Multi-step / multi-deliverable structure (numbered items, bullets, conjunctions)
        if (Regex.IsMatch(clean, @"(\b1\.|\b2\.|\n-\s|\n\*\s)"))
            score += 2;
        if (Regex.IsMatch(clean, @"\b(and also|hem\b.*\bhem|ayrıca|ve aynı zamanda|birlikte|parallel)\b", RegexOptions.IgnoreCase) ||
            clean.Count(c => c == ',') >= 2)
            score += 1;

        // Signal 3: Multiple explicit file / extension / @mention targets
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

        // Never exceed model's supported MaxOutputTokens (`Math.Min`), and reserve at least 60% of window for input + safety margin!
        int maxWindowShareForOut = Math.Max(128, (int)(window * 0.40));
        int maxOut = Math.Min(Math.Min(desired, modelCap), maxWindowShareForOut);
        maxOut = Math.Clamp(maxOut, Math.Min(128, window / 4), Math.Max(128, window - 256));

        // 12% safety margin accounts for heuristic vs real BPE tokenizer variance
        int safetyReserve = Math.Clamp((int)(window * 0.12), 128, 2048);
        int availableInput = Math.Max(256, window - maxOut - safetyReserve);

        // Strict guarantee: availableInput + maxOut <= window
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
        // Step 1: Cap any individual oversized tool output (including on iteration 1 right after a large read_file!)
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

        // Step 2: Compact older consumed tool outputs while keeping initial KV-cache prefix untouched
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

        // Step 3: Final hard invariant — if total messages STILL exceed availableInputBudget (e.g. small 2k-4k context window),
        // drop oldest prior history turns or clip the largest non-system message so we NEVER exceed model capacity!
        currentTokens = EstimateMessagesTokens(messages);
        while (currentTokens > availableInputBudget && messages.Count > 2)
        {
            // Find earliest removable prior user/assistant message before the active turn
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
            // Clip largest message proportionally to fit remaining window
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

    private async Task<(ToolExecutionRecord Record, PendingDiffChange? Diff)> ExecuteToolWithDiffCaptureAsync(
        LlmToolCall call,
        ToolExecutionContext context,
        CancellationToken ct)
    {
        var record = await _toolBroker.ExecuteToolAsync(call, context, ct);
        PendingDiffChange? diff = null;
        if (record.ResultContent.Contains("\"__diff\":", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(record.ResultContent);
                if (doc.RootElement.TryGetProperty("__diff", out var diffElem))
                {
                    diff = JsonSerializer.Deserialize<PendingDiffChange>(diffElem.GetRawText());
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
        return (record, diff);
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

    private async Task<List<LlmChatMessage>> BuildConversationHistoryAsync(
        ChatSession session,
        string workspace,
        string systemPrompt,
        string enrichedContext,
        string multitaskSynthesisContext,
        int availableInputBudget,
        CancellationToken ct)
    {
        int usedTokens = _contextEngine.EstimateTokens(systemPrompt)
                         + _contextEngine.EstimateTokens(enrichedContext)
                         + _contextEngine.EstimateTokens(multitaskSynthesisContext);

        var latestUser = session.Messages.LastOrDefault()?.Content ?? string.Empty;
        usedTokens += _contextEngine.EstimateTokens(latestUser) + 64;

        int remainingBudget = Math.Max(1200, availableInputBudget - usedTokens);
        int sessionFilesBudget = Math.Min(4500, remainingBudget / 2);
        int chatHistoryBudget = Math.Max(800, remainingBudget - sessionFilesBudget);

        // Collect all files touched in this session (oldest -> newest)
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

        // Select recent history messages dynamically from newest backwards within chatHistoryBudget
        var selectedHistoryReversed = new List<LlmChatMessage>();
        int historyTokensUsed = 0;
        int omittedCount = 0;

        for (int i = allPrior.Count - 1; i >= 0; i--)
        {
            var m = allPrior[i];
            if (m.Role is not ("user" or "assistant")) continue;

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

    private static string TruncateShort(string s, int max)
        => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "...";

    private static string BuildTitle(string prompt)
    {
        var clean = (prompt ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (string.IsNullOrWhiteSpace(clean)) return "New Chat";
        return clean.Length <= 44 ? clean : clean[..44] + "...";
    }
}
