using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Verification;

/// <summary>Checks that a change set leaves the project with the manifests and declared packages it needs to build.</summary>
internal static class ProjectManifestVerifier
{
    private static readonly Regex JsImportPackageRegex = new(
        @"(?:from\s+|import\s*\(\s*|require\s*\(\s*)[""']([a-zA-Z0-9@][a-zA-Z0-9._\-/]*)[""']",
        RegexOptions.Compiled);

    private static readonly HashSet<string> BuiltInNodeModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "fs", "fs/promises", "path", "os", "http", "https", "url", "util", "crypto", "stream", "events",
        "child_process", "net", "tls", "zlib", "assert", "buffer", "querystring", "readline", "worker_threads"
    };

    public static void VerifyProjectManifestCompleteness(
        ProjectDirectoryLocator projectLocator,
        string canonicalRoot,
        IReadOnlyList<PendingDiffChange> changes,
        bool onDisk,
        List<string> checkersUsed,
        List<string> errors)
    {
        // Build virtual view of existing + proposed file paths
        var proposedByRel = changes.ToDictionary(
            c => c.RelativePath.Replace('\\', '/').TrimStart('/'),
            c => c.ProposedContent ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        bool HasFileAnywhere(string fileNameOrPattern)
        {
            if (proposedByRel.Keys.Any(k => SourceStructureChecks.MatchesFileNameOrExtension(k, fileNameOrPattern)))
                return true;
            try
            {
                return Directory.EnumerateFiles(canonicalRoot, fileNameOrPattern, SearchOption.AllDirectories)
                    .Any(f => !f.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        // Check A: TypeScript / TSX / JSX project files require package.json (and tsconfig.json for .ts/.tsx)
        var tsOrJsxChanges = changes.Where(c =>
        {
            var p = c.RelativePath;
            return (p.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
                    p.EndsWith(".jsx", StringComparison.OrdinalIgnoreCase) ||
                    (p.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)));
        }).ToList();

        if (tsOrJsxChanges.Count > 0)
        {
            checkersUsed.Add("manifest-check");
            bool hasPackageJson = HasFileAnywhere("package.json");
            bool needsTsConfig = tsOrJsxChanges.Any(c =>
                c.RelativePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase));
            bool hasTsConfig = !needsTsConfig || HasFileAnywhere("tsconfig.json");

            var missingManifests = new List<string>();
            if (!hasPackageJson) missingManifests.Add("package.json");
            if (!hasTsConfig) missingManifests.Add("tsconfig.json");

            if (missingManifests.Count > 0)
            {
                errors.Add(
                    $"PROJECT INCOMPLETE — MISSING MANIFESTS ({string.Join(", ", missingManifests)}): " +
                    $"You created TypeScript/React source files ({string.Join(", ", tsOrJsxChanges.Take(3).Select(c => c.RelativePath))}), " +
                    $"but the workspace has NO {string.Join(" or ", missingManifests)}! The project cannot be installed (`npm install`) or run (`npm run dev` / `npm run build`). " +
                    $"Create complete, valid {string.Join(" and ", missingManifests)} (plus required framework config & global CSS files) right now.");
                return;
            }

            // Check imported npm packages against package.json dependencies!
            string? pkgJsonText = null;
            if (proposedByRel.TryGetValue("package.json", out var propPkg))
            {
                pkgJsonText = propPkg;
            }
            else if (onDisk)
            {
                var nearestPkgDir = projectLocator.FindNearest(canonicalRoot, tsOrJsxChanges[0].RelativePath, "package.json");
                if (nearestPkgDir is not null)
                {
                    var pkgFile = Path.Combine(nearestPkgDir, "package.json");
                    if (File.Exists(pkgFile)) pkgJsonText = File.ReadAllText(pkgFile);
                }
            }

            if (!string.IsNullOrWhiteSpace(pkgJsonText))
            {
                ValidateImportedPackagesDeclaredInPackageJson(pkgJsonText, changes, errors);
            }
        }

        // Check B: Runnable C# application files (Program.cs / Main / WebApplication / appsettings.json) require a .csproj file
        var csChanges = changes.Where(c => c.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();
        bool hasRunnableCSharpAppMarker = csChanges.Any(c =>
        {
            var fileName = Path.GetFileName(c.RelativePath);
            var body = c.ProposedContent ?? string.Empty;
            return fileName.Equals("Program.cs", StringComparison.OrdinalIgnoreCase) ||
                   fileName.Equals("Startup.cs", StringComparison.OrdinalIgnoreCase) ||
                   body.Contains("static void Main", StringComparison.Ordinal) ||
                   body.Contains("static async Task Main", StringComparison.Ordinal) ||
                   body.Contains("WebApplication.CreateBuilder", StringComparison.Ordinal) ||
                   body.Contains("Host.CreateDefaultBuilder", StringComparison.Ordinal);
        }) || proposedByRel.Keys.Any(k => Path.GetFileName(k).Equals("appsettings.json", StringComparison.OrdinalIgnoreCase));

        if (csChanges.Count > 0 && hasRunnableCSharpAppMarker)
        {
            checkersUsed.Add("manifest-check");
            if (!HasFileAnywhere("*.csproj"))
            {
                errors.Add(
                    $"PROJECT INCOMPLETE — MISSING .csproj: Runnable C# application files ({string.Join(", ", csChanges.Take(3).Select(c => c.RelativePath))}) were created without any `.csproj` project file! Create a valid `.csproj` so `dotnet build` can compile and run the project.");
            }
        }
    }

    private static void ValidateImportedPackagesDeclaredInPackageJson(
        string packageJsonContent,
        IReadOnlyList<PendingDiffChange> changes,
        List<string> errors)
    {
        try
        {
            using var doc = JsonDocument.Parse(packageJsonContent);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var section in new[] { "dependencies", "devDependencies", "peerDependencies" })
            {
                if (doc.RootElement.TryGetProperty(section, out var obj) && obj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in obj.EnumerateObject())
                    {
                        declared.Add(prop.Name);
                    }
                }
            }

            var missingPkgs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ch in changes)
            {
                var ext = Path.GetExtension(ch.RelativePath).ToLowerInvariant();
                if (ext is not (".ts" or ".tsx" or ".js" or ".jsx" or ".mjs")) continue;

                foreach (Match m in JsImportPackageRegex.Matches(ch.ProposedContent ?? string.Empty))
                {
                    var spec = m.Groups[1].Value;
                    if (spec.StartsWith('.') || spec.StartsWith('/') || spec.StartsWith("@/") || spec.StartsWith("~/") || spec.StartsWith("node:"))
                        continue;

                    // Extract npm package root name (`@scope/pkg/sub` -> `@scope/pkg`, `next/navigation` -> `next`)
                    string pkgName;
                    if (spec.StartsWith('@'))
                    {
                        var parts = spec.Split('/');
                        pkgName = parts.Length >= 2 ? $"{parts[0]}/{parts[1]}" : spec;
                    }
                    else
                    {
                        pkgName = spec.Split('/')[0];
                    }

                    if (BuiltInNodeModules.Contains(pkgName)) continue;
                    if (!declared.Contains(pkgName))
                    {
                        missingPkgs.Add(pkgName);
                    }
                }
            }

            if (missingPkgs.Count > 0)
            {
                errors.Add(
                    $"MISSING NPM DEPENDENCIES IN package.json: Your source files import [{string.Join(", ", missingPkgs)}], " +
                    $"but they are NOT declared in `package.json` dependencies/devDependencies! Add them to `package.json` so `npm install` and `npm run build` succeed.");
            }
        }
        catch
        {
            // Malformed JSON is already reported by json-parse check
        }
    }
}
