using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <summary>What the hooks of one event decided.</summary>
/// <param name="Blocked">A hook blocked (PreToolUse, UserPromptSubmit) or sent the turn back (Stop).</param>
/// <param name="Reason">Why, as the hook reported it (untrusted text, capped).</param>
/// <param name="Feedback">PostToolUse output to append to the tool result (untrusted text, capped); null when none.</param>
public sealed record HookDispatchResult(
    bool Blocked,
    string? Reason,
    string? Feedback,
    IReadOnlyList<HookRunInfo> Runs)
{
    public static HookDispatchResult None { get; } = new(false, null, null, []);
}
