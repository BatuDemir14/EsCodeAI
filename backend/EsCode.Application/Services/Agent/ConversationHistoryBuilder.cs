using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Builds the message list sent to the model (system prompt, selected prior messages, final user prompt
/// with workspace context) and keeps it inside the input token budget while the tool loop grows it.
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
        int usedTokens = _contextEngine.EstimateTokens(systemPrompt)
                         + _contextEngine.EstimateTokens(enrichedContext)
                         + _contextEngine.EstimateTokens(multitaskSynthesisContext);

        var latestUser = session.Messages.LastOrDefault()?.Content ?? string.Empty;
        usedTokens += _contextEngine.EstimateTokens(latestUser) + 64;

        int remainingBudget = Math.Max(1200, availableInputBudget - usedTokens);
        int sessionFilesBudget = Math.Min(4000, remainingBudget / 2);
        int chatHistoryBudget = Math.Max(800, remainingBudget - sessionFilesBudget);

        var allPrior = session.Messages.Take(Math.Max(0, session.Messages.Count - 1)).ToList();
        var sessionTouchedFiles = CollectSessionTouchedFiles(allPrior);
        var (selectedHistory, omittedCount) = SelectPriorMessages(allPrior, chatHistoryBudget, isApprovedPlanExecution);

        var list = new List<LlmChatMessage>
        {
            new("system", systemPrompt, CacheablePrefixLength: Math.Clamp(systemPromptStableLength, 0, systemPrompt.Length))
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

            string formatted = FormatPriorMessageForContext(m);
            int msgTokens = _contextEngine.EstimateTokens(formatted) + 8;

            if (historyTokensUsed + msgTokens > chatHistoryBudget && selectedReversed.Count >= 2)
            {
                omittedCount = i + 1;
                break;
            }

            selectedReversed.Add(new LlmChatMessage(m.Role, _contextEngine.TruncateToTokenBudget(formatted, 1800)));
            historyTokensUsed += Math.Min(msgTokens, 1800);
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
