using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>
/// What a tool call runs against: the open workspace (one or more roots), the mode and the settings.
/// <c>TurnId</c> identifies the agent turn, for limits that count per turn (null outside an agent turn).
/// <c>Permissions</c> carries the session's permission mode and turn data (issue #55); null behaves as "ask".
/// </summary>
public sealed record ToolExecutionContext(
    Workspace Workspace,
    ModeProfile ActiveMode,
    AppSettings Settings,
    string? SessionId = null,
    string? TurnId = null,
    PermissionScope? Permissions = null)
{
    /// <summary>Context over a single folder, for callers that only know a path.</summary>
    public ToolExecutionContext(string workspacePath, ModeProfile activeMode, AppSettings settings, string? sessionId = null, string? turnId = null)
        : this(Workspace.SingleRoot(workspacePath), activeMode, settings, sessionId, turnId)
    {
    }

    /// <summary>Path of the first root; empty when no folder is open.</summary>
    public string WorkspacePath => Workspace.Roots.FirstOrDefault()?.Path ?? string.Empty;
}
