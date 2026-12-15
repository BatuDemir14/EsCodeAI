namespace EsCode.Domain.Enums;

/// <summary>
/// Per-session permission modes (issue #55): how much the agent may do without asking. Stored as these strings with
/// the session and in the settings. The read-only Plan work mode is separate (a mode profile) and keeps its rules.
/// <list type="bullet">
/// <item><see cref="Ask"/> (default): file edits land in review; terminal commands follow the terminal approval
/// policy (<c>ask</c>/<c>auto_build</c>/<c>auto_all</c>), MCP and web actions are asked.</item>
/// <item><see cref="AcceptEdits"/>: file creation and targeted edits inside the workspace are applied and kept without
/// review; terminal and external actions as in <see cref="Ask"/>.</item>
/// <item><see cref="Auto"/>: no stop for approval where only policy asked: actions go through the rules and the
/// optional model evaluator; anything risky, unclear or guarded is still asked (or refused).</item>
/// </list>
/// The tool-level guards of issue #52 are a hard floor in every mode.
/// </summary>
public static class PermissionModes
{
    public const string Ask = "ask";
    public const string AcceptEdits = "accept_edits";
    public const string Auto = "auto";

    public static IReadOnlyList<string> All { get; } = [Ask, AcceptEdits, Auto];

    /// <summary>The known mode a value names (case and separator tolerant), or null for an unknown or empty value.</summary>
    public static string? Parse(string? value)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_');
        return normalized switch
        {
            Ask or "default" => Ask,
            AcceptEdits or "acceptedits" => AcceptEdits,
            Auto => Auto,
            _ => null
        };
    }

    /// <summary>The known mode a value names, else <see cref="Ask"/> (fail closed).</summary>
    public static string Normalize(string? value) => Parse(value) ?? Ask;
}
