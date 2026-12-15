namespace EsCode.Domain.Models;

/// <summary>
/// One finished run of a user-defined hook, as the chat shows it on one line (name, duration, outcome) and the
/// hook list shows it as the last run. <see cref="Message"/> is the hook's own output or the reason it did not
/// run; it is untrusted text and only ever displayed as text.
/// </summary>
/// <param name="Event">PreToolUse, PostToolUse, UserPromptSubmit or Stop.</param>
/// <param name="Source">"user" (application data directory) or "workspace" (<c>.escode/hooks.json</c>).</param>
/// <param name="Name">The command as configured, for display.</param>
/// <param name="HookKey">Stable key of the hook definition (enable/disable, last run).</param>
/// <param name="ToolName">The tool the hook ran for; null for prompt and stop hooks.</param>
/// <param name="Outcome">ok, blocked, warning, timeout or error.</param>
/// <param name="ExitCode">Exit code of the process; null when it did not start or was killed.</param>
public sealed record HookRunInfo(
    string Event,
    string Source,
    string Name,
    string HookKey,
    string? ToolName,
    string Outcome,
    int? ExitCode,
    long DurationMs,
    string? Message,
    DateTime FinishedAtUtc);
