using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The scope guard of agent edits (issue #52): decides whether a change to a file touches protected content and
/// must be approved by the user before it is written. Protected:
/// <list type="bullet">
/// <item>identity/version fields of project manifests (<c>package.json</c>, <c>composer.json</c>, MSBuild project files,
/// <c>pyproject.toml</c>, <c>Cargo.toml</c>, <c>go.mod</c>, <c>setup.cfg</c>);</item>
/// <item>removing a dependency or a script from those manifests;</item>
/// <item>any change to <c>.github/workflows/**</c>, lock files and <c>.env*</c> (also when the file is new);</item>
/// <item>large deletions: more than <see cref="EditGuardThresholds.MaxRemovedLines"/> removed lines, more than
/// <see cref="EditGuardThresholds.MaxRemovedPercent"/> percent of the file, or emptying a file.</item>
/// </list>
/// A manifest that cannot be parsed (before or after the change) is protected: the guard never fails open.
/// </summary>
public static class EditScopeGuard
{
    public const string IdentityRule = "manifest-identity";
    public const string RemovalRule = "manifest-removal";
    public const string UnparsableRule = "manifest-unparsable";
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

        if (original is null) return hits;

        hits.AddRange(ManifestRules.Compare(relativePath, original, proposed));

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
