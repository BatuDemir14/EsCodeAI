using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The scope guard of agent edits (issue #52): decides whether a change to a file touches protected content and
/// must be approved by the user before it is written. Protected:
/// <list type="bullet">
/// <item>creating a project manifest, or any change to one that is not PROVABLY additive (see <see cref="ManifestRules"/>);</item>
/// <item>build/test configuration that entry points execute (see <see cref="ProtectedPaths"/>), and anything under <c>.git</c>;</item>
/// <item>any change to <c>.github/workflows/**</c>, lock files and <c>.env*</c> (also when the file is new);</item>
/// <item>large deletions: more than <see cref="EditGuardThresholds.MaxRemovedLines"/> removed lines, more than
/// <see cref="EditGuardThresholds.MaxRemovedPercent"/> percent of the file, or emptying a file.</item>
/// </list>
/// Paths are matched in their <see cref="GuardPath"/> form; anything doubtful is protected: the guard never fails open.
/// </summary>
public static class EditScopeGuard
{
    public const string ManifestRule = ManifestRules.ManifestRule;
    public const string LargeDeletionRule = "large-deletion";

    /// <summary>The rules the change triggers; empty when it may be applied without asking.</summary>
    /// <param name="relativePath">Workspace-relative path (either slash).</param>
    /// <param name="original">Current content; null when the file does not exist yet.</param>
    /// <param name="proposed">Content after the change.</param>
    /// <param name="removedLines">Lines the change removes (from the line diff of <paramref name="original"/> and <paramref name="proposed"/>).</param>
    public static IReadOnlyList<GuardRuleHit> Evaluate(
        string relativePath,
        string? original,
        string proposed,
        int removedLines,
        EditGuardThresholds thresholds)
    {
        var hits = new List<GuardRuleHit>();
        var displayPath = relativePath.Replace('\\', '/');

        if (ProtectedPaths.RuleFor(relativePath) is { } pathRule)
        {
            hits.Add(new GuardRuleHit(pathRule, ProtectedPaths.TextFor(pathRule), [displayPath]));
        }

        hits.AddRange(ManifestRules.Compare(relativePath, original, proposed));
        if (original is null) return hits;

        if (LargeDeletion(original, proposed, removedLines, thresholds) is { } detail)
        {
            hits.Add(new GuardRuleHit(LargeDeletionRule, "Büyük silme: düzenleme dosyadan çok sayıda satır siliyor", [detail]));
        }
        return hits;
    }

    private static string? LargeDeletion(string original, string proposed, int removedLines, EditGuardThresholds thresholds)
    {
        var limits = $"eşik: {thresholds.MaxRemovedLines} satır / %{thresholds.MaxRemovedPercent}";
        if (!string.IsNullOrWhiteSpace(original) && string.IsNullOrWhiteSpace(proposed))
        {
            return $"Dosyanın tüm içeriği siliniyor ({removedLines} satır)";
        }

        int totalLines = string.IsNullOrEmpty(original) ? 0 : original.Replace("\r\n", "\n").Split('\n').Length;
        if (totalLines == 0 || removedLines <= 0) return null;
        int percent = (int)Math.Round(removedLines * 100.0 / totalLines);

        if (removedLines > thresholds.MaxRemovedLines)
        {
            return $"{removedLines} satır siliniyor (dosyanın %{percent}'i; {limits})";
        }
        if (removedLines >= EditGuardThresholds.MinLinesForPercentRule &&
            removedLines * 100L > (long)thresholds.MaxRemovedPercent * totalLines)
        {
            return $"{removedLines} / {totalLines} satır siliniyor (%{percent}; {limits})";
        }
        return null;
    }
}
