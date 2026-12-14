using System.Text;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>Renders a stored chat message as the text the model (or the summariser) sees for it.</summary>
public static class PriorMessageFormatter
{
    public static string Format(ChatMessage m)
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

    /// <summary>The system message that stands in for the messages a summary replaced.</summary>
    public static string FormatSummary(ChatMessage summary) =>
        $"[Summary of the earlier conversation. It replaces {summary.CompactedMessageCount} older message(s) that are no longer included in this request; treat it as what happened so far.]\n{summary.Content}";
}
