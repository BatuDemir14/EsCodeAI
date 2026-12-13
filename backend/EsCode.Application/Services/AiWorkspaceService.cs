using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EsCode.Application.Services;

/// <summary>
/// P1.2 — Çalışma alanında 0-token deterministik `.ai/` yapısı (manifest, repo-map, kademeli skill yükleme) oluşturur.
/// </summary>
public static class AiWorkspaceService
{
    private static readonly Regex SymbolSignatureRegex = new(
        @"^\s*(?:export\s+(?:default\s+)?)?(?:(?:public|internal|private|protected)\s+)?(?:async\s+)?(?:sealed\s+|static\s+|abstract\s+)?(?:class|interface|record|struct|enum|function|def|const)\s+([A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Compiled);

    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".ai", "node_modules", "bin", "obj", "dist", "build", ".next", "__pycache__", ".venv"
    };

    private static readonly HashSet<string> SourceExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".ts", ".tsx", ".js", ".jsx", ".py", ".go", ".rs"
    };

    public static void EnsureInitializedAndRefreshIndex(string workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
            return;

        var aiRoot = Path.Combine(workspaceRoot, ".ai");
        var indexDir = Path.Combine(aiRoot, "index");
        var skillsDir = Path.Combine(aiRoot, "skills");
        var templatesDir = Path.Combine(aiRoot, "templates");
        var orchestratorDir = Path.Combine(aiRoot, "orchestrator");

        Directory.CreateDirectory(aiRoot);
        Directory.CreateDirectory(indexDir);
        Directory.CreateDirectory(skillsDir);
        Directory.CreateDirectory(templatesDir);
        Directory.CreateDirectory(orchestratorDir);

        var gitIgnorePath = Path.Combine(aiRoot, ".gitignore");
        if (!File.Exists(gitIgnorePath))
        {
            File.WriteAllText(gitIgnorePath, "index/\n*.tmp\n", new UTF8Encoding(false));
        }

        var manifestPath = Path.Combine(aiRoot, "manifest.json");
        var detectedStack = DetectStack(workspaceRoot);
        bool shouldWriteManifest = !File.Exists(manifestPath);
        if (!shouldWriteManifest)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var existingStack = doc.RootElement.TryGetProperty("stack", out var sProp) ? sProp.GetString() : null;
                if (!string.Equals(existingStack, detectedStack, StringComparison.OrdinalIgnoreCase))
                {
                    shouldWriteManifest = true;
                }
            }
            catch
            {
                shouldWriteManifest = true;
            }
        }

        if (shouldWriteManifest)
        {
            var manifestJson = JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                stack = detectedStack,
                updatedAtUtc = DateTime.UtcNow.ToString("O")
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(manifestPath, manifestJson, new UTF8Encoding(false));
        }

        var repoMapPath = Path.Combine(indexDir, "repo-map.md");
        var repoMap = BuildCompactRepoMap(workspaceRoot, maxFiles: 40);
        File.WriteAllText(repoMapPath, repoMap, new UTF8Encoding(false));
    }

    public static string ReadCompactContextForPrompt(string workspaceRoot, int maxChars = 1600)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot)) return string.Empty;
        var repoMapPath = Path.Combine(workspaceRoot, ".ai", "index", "repo-map.md");
        if (!File.Exists(repoMapPath)) return string.Empty;

        try
        {
            var text = File.ReadAllText(repoMapPath);
            return text.Length <= maxChars ? text : text[..maxChars] + "\n... (repo-map truncated)";
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string DetectStack(string root)
    {
        if (File.Exists(Path.Combine(root, "package.json"))) return "node-typescript";
        if (Directory.EnumerateFiles(root, "*.sln", SearchOption.TopDirectoryOnly).Any() ||
            Directory.EnumerateFiles(root, "*.csproj", SearchOption.TopDirectoryOnly).Any()) return "dotnet-csharp";
        if (File.Exists(Path.Combine(root, "pyproject.toml")) || File.Exists(Path.Combine(root, "requirements.txt"))) return "python";
        return "generic";
    }

    private static string BuildCompactRepoMap(string root, int maxFiles)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# .ai/index/repo-map");
        int count = 0;

        foreach (var file in EnumerateSourceFiles(root))
        {
            if (count >= maxFiles) break;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var symbols = ExtractTopSymbols(file, maxSymbols: 5);
            sb.AppendLine(symbols.Count > 0
                ? $"- {rel}: {string.Join(", ", symbols)}"
                : $"- {rel}");
            count++;
        }

        return sb.ToString().TrimEnd();
    }

    private static IEnumerable<string> EnumerateSourceFiles(string dir)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir); }
        catch { yield break; }

        foreach (var f in files)
        {
            if (SourceExts.Contains(Path.GetExtension(f))) yield return f;
        }

        IEnumerable<string> subDirs;
        try { subDirs = Directory.EnumerateDirectories(dir); }
        catch { yield break; }

        foreach (var sub in subDirs)
        {
            var name = Path.GetFileName(sub);
            if (IgnoredDirs.Contains(name)) continue;
            foreach (var nested in EnumerateSourceFiles(sub))
                yield return nested;
        }
    }

    private static List<string> ExtractTopSymbols(string filePath, int maxSymbols)
    {
        var list = new List<string>();
        try
        {
            foreach (var line in File.ReadLines(filePath).Take(160))
            {
                var m = SymbolSignatureRegex.Match(line);
                if (m.Success)
                {
                    var sym = m.Groups[1].Value;
                    if (!list.Contains(sym, StringComparer.Ordinal))
                    {
                        list.Add(sym);
                        if (list.Count >= maxSymbols) break;
                    }
                }
            }
        }
        catch { }
        return list;
    }
}
