using EsCode.Application.Models.Observability;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Names the rule or guard that refused a tool call, from the result the refusing layer wrote. Read-only: the
/// layers keep their own wording and this only recognises it, so an unrecognised refusal is
/// <see cref="ToolDecisionSources.ToolGuard"/>.
/// </summary>
public static class ToolDecisionClassifier
{
    private static readonly (string Marker, string Source)[] Markers =
    [
        ("ToolBroker Denied: Unknown tool", ToolDecisionSources.UnknownTool),
        ("ToolBroker Permission Denied", ToolDecisionSources.ModePolicy),
        ("only permits read-only terminal inspection", ToolDecisionSources.ModePolicy),
        ("Invalid tool arguments", ToolDecisionSources.InvalidArguments),
        ("Plan Guard Blocked", ToolDecisionSources.PlanGuard),
        ("PreToolUse hook blocked", ToolDecisionSources.Hook),
        ("matches CommandDenylist", ToolDecisionSources.CommandDenylist),
        ("User declined terminal command", ToolDecisionSources.UserTerminal),
        ("User declined MCP tool", ToolDecisionSources.UserMcp),
        ("web_fetch not approved", ToolDecisionSources.WebApproval)
    ];

    /// <summary>Null for an allowed call.</summary>
    public static string? DecidedBy(ToolExecutionRecord record)
    {
        if (record.Allowed) return null;
        var text = record.ResultContent ?? string.Empty;
        foreach (var (marker, source) in Markers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return source;
        }
        return ToolDecisionSources.ToolGuard;
    }

    public static string Outcome(ToolExecutionRecord record) =>
        !record.Allowed ? "denied" : (record.Success ? "ok" : "error");
}
