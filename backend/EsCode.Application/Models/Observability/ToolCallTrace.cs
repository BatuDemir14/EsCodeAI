using EsCode.Domain.Models;

namespace EsCode.Application.Models.Observability;

/// <summary>One tool call of a turn: what ran, how long, how it ended and who decided whether it could run.</summary>
public sealed class ToolCallTrace
{
    public string CallId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Index of the model call that requested it.</summary>
    public int ModelCallIndex { get; set; }

    public long StartOffsetMs { get; set; }
    public long DurationMs { get; set; }

    /// <summary><c>ok</c>, <c>error</c> or <c>denied</c>.</summary>
    public string Outcome { get; set; } = "ok";

    /// <summary><c>allowed</c> or <c>denied</c>.</summary>
    public string Decision { get; set; } = "allowed";

    /// <summary>The rule or guard that denied the call (see <see cref="ToolDecisionSources"/>); null when it was allowed.</summary>
    public string? DecidedBy { get; set; }

    /// <summary>The start of the arguments, capped; full arguments stay with the chat message.</summary>
    public string ArgumentsPreview { get; set; } = string.Empty;

    /// <summary>The start of the result the model read, capped.</summary>
    public string ResultPreview { get; set; } = string.Empty;

    public List<HookRunInfo> Hooks { get; set; } = [];

    /// <summary>
    /// Decisions of the permission layer about this call (issue #55): rules and evaluator verdicts (allowed, asked,
    /// refused) with their reason. Empty outside Auto mode and in traces written before it existed.
    /// </summary>
    public List<PermissionDecisionInfo> Permissions { get; set; } = [];
}
