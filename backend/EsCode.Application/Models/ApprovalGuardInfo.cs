namespace EsCode.Application.Models;

/// <summary>
/// Why a guarded approval (kind <c>edit</c> or <c>delete</c>) was asked for: the rules that fired, the changed lines
/// of an edit and, for a recursive or wildcard deletion, a warning the approval card shows prominently. Guarded
/// approvals can only be granted once; they never extend to the session or to settings.
/// </summary>
/// <param name="Rules">Every rule that fired, in a fixed order.</param>
/// <param name="ChangedLines">For an edit: the removed (<c>-</c>) and added (<c>+</c>) lines, capped; empty for a command.</param>
/// <param name="Path">For an edit: the workspace address of the file.</param>
/// <param name="Warning">Prominent warning (recursive or wildcard deletion), or null.</param>
public sealed record ApprovalGuardInfo(
    IReadOnlyList<GuardRuleHit> Rules,
    IReadOnlyList<string> ChangedLines,
    string? Path = null,
    string? Warning = null)
{
    /// <summary>The rule codes, comma separated, for tool results and audit entries.</summary>
    public string RuleCodes => string.Join(", ", Rules.Select(r => r.Rule).Distinct(StringComparer.Ordinal));
}
