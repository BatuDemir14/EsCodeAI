using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The manifest part of <see cref="EditScopeGuard"/>: picks a reader by file name, reads both versions and reports
/// changed identity fields and removed dependencies/scripts. Unparsable → protected.
/// </summary>
internal static class ManifestRules
{
    /// <summary>The reader for a manifest file name, or null when the file is not a manifest.</summary>
    public static Func<string, ManifestSnapshot?>? ReaderFor(string relativePath)
    {
        var lower = GuardPath.Normalize(relativePath).FileName;
        return lower switch
        {
            "package.json" => JsonManifestReader.ReadPackageJson,
            "composer.json" => JsonManifestReader.ReadComposerJson,
            "pyproject.toml" => LineManifestReaders.ReadPyProject,
            "cargo.toml" => LineManifestReaders.ReadCargo,
            "go.mod" => LineManifestReaders.ReadGoMod,
            "setup.cfg" => LineManifestReaders.ReadSetupCfg,
            _ when lower.EndsWith(".csproj", StringComparison.Ordinal) || lower.EndsWith(".fsproj", StringComparison.Ordinal) ||
                   lower.EndsWith(".vbproj", StringComparison.Ordinal) || lower.EndsWith(".props", StringComparison.Ordinal) ||
                   lower.EndsWith(".targets", StringComparison.Ordinal) => MsBuildManifestReader.Read,
            _ => null
        };
    }

    public static IEnumerable<GuardRuleHit> Compare(string relativePath, string original, string proposed)
    {
        var reader = ReaderFor(relativePath);
        if (reader is null) yield break;
        var name = relativePath.Replace('\\', '/').Split('/')[^1];

        var before = reader(original);
        var after = reader(proposed);
        if (before is null || after is null)
        {
            var which = before is null && after is null ? "önceki ve yeni içerik" : before is null ? "önceki içerik" : "yeni içerik";
            yield return new GuardRuleHit(
                EditScopeGuard.UnparsableRule,
                "Yapılandırma dosyası çözümlenemedi; güvenlik için korumalı sayıldı",
                [$"{name}: {which} çözümlenemedi"]);
            yield break;
        }

        var changed = before.Identity.Keys.Union(after.Identity.Keys)
            .Where(k => !string.Equals(Value(before, k), Value(after, k), StringComparison.Ordinal))
            .Select(k => $"{name} {k}: {Value(before, k) ?? "(yok)"} → {Value(after, k) ?? "(silindi)"}")
            .ToList();
        if (changed.Count > 0)
        {
            yield return new GuardRuleHit(EditScopeGuard.IdentityRule, "Proje kimliği veya sürüm alanı değişiyor", changed);
        }

        var removed = before.Entries.Where(e => !after.Entries.Contains(e))
            .Concat(after.Entries.Where(e => e.Contains(" Remove=", StringComparison.Ordinal) && !before.Entries.Contains(e)))
            .OrderBy(e => e, StringComparer.Ordinal)
            .Select(e => $"{name} {e} siliniyor")
            .ToList();
        if (removed.Count > 0)
        {
            yield return new GuardRuleHit(EditScopeGuard.RemovalRule, "Bağımlılık veya betik siliniyor", removed);
        }
    }

    private static string? Value(ManifestSnapshot snapshot, string key) =>
        snapshot.Identity.TryGetValue(key, out var value) ? value : null;
}
