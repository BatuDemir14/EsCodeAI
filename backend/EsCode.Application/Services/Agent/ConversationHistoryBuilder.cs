using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Builds the message list sent to the model (system prompt, selected prior messages, final user prompt
/// with workspace context) and keeps it inside the input token budget while the tool loop grows it.
/// Messages a summary replaced (see <see cref="ChatCompactor"/>) are left out and the summary is sent instead;
/// dropping the oldest messages here is the fallback for when no summary could be made.
/// </summary>
public sealed class ConversationHistoryBuilder : IConversationHistoryBuilder
{
    private readonly IContextEngine _contextEngine;
    private readonly IWorkspaceService _workspaceService;

    public ConversationHistoryBuilder(IContextEngine contextEngine, IWorkspaceService workspaceService)
    {
        _contextEngine = contextEngine;
        _workspaceService = workspaceService;
    }

    public async Task<List<LlmChatMessage>> BuildAsync(
        ChatSession session,
        string workspace,
        string systemPrompt,
        string enrichedContext,
        string multitaskSynthesisContext,
        int availableInputBudget,
        bool isApprovedPlanExecution,
        int systemPromptStableLength = 0,
        CancellationToken ct = default)
    {
        var latest = session.Messages.LastOrDefault();
        var latestUser = latest?.ExpandedContent ?? latest?.Content ?? string.Empty;
        int usedTokens = HistoryBudget.FixedTokens(_contextEngine, systemPrompt, enrichedContext, multitaskSynthesisContext, latestUser);
        var (sessionFilesBudget, chatHistoryBudget) = HistoryBudget.Split(availableInputBudget, usedTokens);

        var allPrior = session.Messages.Take(Math.Max(0, session.Messages.Count - 1)).ToList();
        var sessionTouchedFiles = CollectSessionTouchedFiles(allPrior);

        // Compacted messages stay stored for the user; the model gets the summary that replaced them.
        var livePrior = allPrior.Where(m => !m.IsCompacted).ToList();
        var summary = livePrior.LastOrDefault(CompactionRangeSelector.IsSummary);
        var summaryText = summary is null ? null : PriorMessageFormatter.FormatSummary(summary);
        if (summaryText is not null)
        {
            chatHistoryBudget = Math.Max(800, chatHistoryBudget - _contextEngine.EstimateTokens(summaryText));
        }
        var (selectedHistory, omittedCount) = SelectPriorMessages(livePrior, chatHistoryBudget, isApprovedPlanExecution);

        var list = new List<LlmChatMessage>
        {
            new("system", systemPrompt, CacheablePrefixLength: Math.Clamp(systemPromptStableLength, 0, systemPrompt.Length))
        };

        if (summaryText is not null)
        {
            // Never a system message: the summary is model-written from conversation content. Its text only
            // changes when a new summary is made, so the cached history prefix stays valid between compactions.
            list.Add(new LlmChatMessage("user", summaryText));
            if (selectedHistory.Count == 0 || selectedHistory[0].Role != "assistant")
            {
                list.Add(new LlmChatMessage("assistant", PriorMessageFormatter.SummaryAcknowledgement));
            }
        }

        if (omittedCount > 0)
        {
            var touchedNote = sessionTouchedFiles.Count > 0
                ? $" Files modified earlier in session: {string.Join(", ", sessionTouchedFiles)}."
                : string.Empty;
            list.Add(new LlmChatMessage(
                "system",
                $"[Earlier conversation summary: {omittedCount} older message(s) compacted to fit token budget.{touchedNote}]"));
        }

        // Prior messages are sent identically on the next turn, so the last one closes a cacheable prefix.
        // The final user message below carries per-turn workspace context and is never part of it.
        if (selectedHistory.Count > 0)
        {
            selectedHistory[^1] = selectedHistory[^1] with { CacheBreakpoint = true };
        }
        list.AddRange(selectedHistory);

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
            var sessionFilesBlock = await BuildSessionFilesBlockAsync(
                workspace, sessionTouchedFiles, enrichedContext, sessionFilesBudget, ct);
            if (sessionFilesBlock.Length > 0)
            {
                finalUserPrompt.AppendLine("<session_files_context>");
                finalUserPrompt.AppendLine(sessionFilesBlock);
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

    private static List<string> CollectSessionTouchedFiles(List<ChatMessage> priorMessages)
    {
        var touched = new List<string>();
        foreach (var m in priorMessages)
        {
            if (m.CreatedDiffs is { Count: > 0 })
            {
                foreach (var d in m.CreatedDiffs)
                {
                    touched.RemoveAll(x => string.Equals(x, d.RelativePath, StringComparison.OrdinalIgnoreCase));
                    touched.Add(d.RelativePath);
                }
            }
        }
        return touched;
    }

    /// <summary>Walks prior messages newest-first and keeps as many as fit the chat history budget.</summary>
    private (List<LlmChatMessage> Selected, int OmittedCount) SelectPriorMessages(
        List<ChatMessage> allPrior,
        int chatHistoryBudget,
        bool isApprovedPlanExecution)
    {
        var selectedReversed = new List<LlmChatMessage>();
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
                selectedReversed.Add(new LlmChatMessage("assistant", "[Drafted implementation plan; user approved execution.]"));
                historyTokensUsed += 16;
                continue;
            }

            string formatted = PriorMessageFormatter.Format(m);
            int msgTokens = _contextEngine.EstimateTokens(formatted) + 8;

            if (historyTokensUsed + msgTokens > chatHistoryBudget && selectedReversed.Count >= 2)
            {
                omittedCount = i + 1;
                break;
            }

            selectedReversed.Add(new LlmChatMessage(m.Role, _contextEngine.TruncateToTokenBudget(formatted, HistoryBudget.MaxPriorMessageTokens)));
            historyTokensUsed += Math.Min(msgTokens, HistoryBudget.MaxPriorMessageTokens);
        }

        selectedReversed.Reverse();
        return (selectedReversed, omittedCount);
    }

    private async Task<string> BuildSessionFilesBlockAsync(
        string workspace,
        List<string> sessionTouchedFiles,
        string enrichedContext,
        int sessionFilesBudget,
        CancellationToken ct)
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

        return sessionMemorySb.ToString().Trim();
    }

    public void EnforceHardInputBudget(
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
            // A summary leaves together with the fixed reply that follows it, so roles keep alternating.
            int removeCount = PriorMessageFormatter.IsSummaryText(messages[removeIdx].Content)
                && removeIdx + 1 < messages.Count - 1
                && messages[removeIdx + 1].Content == PriorMessageFormatter.SummaryAcknowledgement ? 2 : 1;
            for (int n = 0; n < removeCount; n++)
            {
                currentTokens -= 6 + _contextEngine.EstimateTokens(messages[removeIdx].Content);
                messages.RemoveAt(removeIdx);
                protectedPrefixCount = Math.Max(1, protectedPrefixCount - 1);
            }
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

    public int EstimateMessagesTokens(IEnumerable<LlmChatMessage> messages)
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
}
