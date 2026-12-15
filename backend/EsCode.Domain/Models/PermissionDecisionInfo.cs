namespace EsCode.Domain.Models;

/// <summary>
/// One decision of the permission layer about a tool call (issue #55), kept in the turn trace so the user can see
/// why an action ran, was asked about or was refused. <see cref="Subject"/> is capped and redacted by the recorder.
/// </summary>
/// <param name="Mode">The session's permission mode (ask, accept_edits, auto).</param>
/// <param name="Action">What was judged: terminal, edit, mcp or web.</param>
/// <param name="Subject">The command, file, tool or URL (capped).</param>
/// <param name="Verdict"><see cref="Allowed"/>, <see cref="Asked"/> or <see cref="Refused"/>.</param>
/// <param name="DecidedBy"><see cref="ByRules"/>, <see cref="ByEvaluator"/> or <see cref="ByAllowlist"/>.</param>
/// <param name="Reason">Short reason (Turkish for rules; the evaluator's own sentence otherwise).</param>
public sealed record PermissionDecisionInfo(
    string Mode,
    string Action,
    string Subject,
    string Verdict,
    string DecidedBy,
    string Reason)
{
    public const string Allowed = "allowed";
    public const string Asked = "asked";
    public const string Refused = "refused";

    public const string ByRules = "rules";
    public const string ByEvaluator = "evaluator";
    public const string ByAllowlist = "allowlist";
}
