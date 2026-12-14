using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Project manifests (issue #52): creating one, and ANY change to an existing one, is asked about, except a change that
/// <see cref="AdditiveManifestChange"/> PROVES purely additive (a new dependency in <c>package.json</c>, a bumped
/// dependency version, a new plain <c>PackageReference</c> in a project file). Manifests: <c>package.json</c>,
/// <c>composer.json</c>, <c>pyproject.toml</c>, <c>Cargo.toml</c>, <c>go.mod</c>, <c>setup.cfg</c>, <c>setup.py</c>, <c>Gemfile</c>,
/// <c>Pipfile</c>, <c>requirements*.txt</c>, <c>pom.xml</c>, <c>build.gradle(.kts)</c>, <c>*.csproj</c>/<c>*.fsproj</c>/<c>*.vbproj</c>
/// (shared MSBuild files and lock files are covered by <see cref="ProtectedPaths"/>).
/// </summary>
internal static class ManifestRules
{
    public const string ManifestRule = "manifest-change";

    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "package.json", "composer.json", "pyproject.toml", "cargo.toml", "go.mod", "go.work", "setup.cfg", "setup.py", "gemfile",
        "pipfile", "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "package.swift", "deno.json", "deno.jsonc"
    };

    public static bool IsManifest(string fileName) =>
        Names.Contains(fileName) ||
        (fileName.StartsWith("requirements", StringComparison.Ordinal) && fileName.EndsWith(".txt", StringComparison.Ordinal)) ||
        fileName.EndsWith(".csproj", StringComparison.Ordinal) || fileName.EndsWith(".fsproj", StringComparison.Ordinal) ||
        fileName.EndsWith(".vbproj", StringComparison.Ordinal);

    /// <param name="original">Current content, or null when the manifest is being created (always asked: it defines what builds and tests run).</param>
    public static IEnumerable<GuardRuleHit> Compare(string relativePath, string? original, string proposed)
    {
        var name = GuardPath.Normalize(relativePath).FileName;
        if (!IsManifest(name) || string.Equals(original, proposed, StringComparison.Ordinal)) yield break;
        if (original is null && name == "package.json" && AdditiveManifestChange.IsInertNewPackageJson(proposed)) yield break;
        if (original is null)
        {
            yield return new GuardRuleHit(ManifestRule, "Yeni proje yapılandırma/bağımlılık dosyası oluşturuluyor", [$"{name}: derleme ve test komutlarının ne çalıştıracağını belirler"]);
            yield break;
        }

        bool additive = name switch
        {
            "package.json" => AdditiveManifestChange.IsAdditivePackageJson(original, proposed),
            _ when name.EndsWith("proj", StringComparison.Ordinal) => AdditiveManifestChange.IsAdditiveProjectFile(original, proposed),
            _ => false
        };
        if (additive) yield break;

        yield return new GuardRuleHit(
            ManifestRule,
            "Proje yapılandırma/bağımlılık dosyası değişiyor (yalnızca ekleme olduğu kanıtlanamadı)",
            [$"{name}: kimlik/sürüm alanları, bağımlılık veya betik silme, koşullar ya da başka bir yapılandırma değişebilir"]);
    }
}
