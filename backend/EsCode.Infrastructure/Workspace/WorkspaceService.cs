using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Workspace;

public sealed class WorkspaceService : IWorkspaceService
{
    private readonly ISettingsService _settingsService;

    private sealed record IndexedFileEntry(string RelativePath, string FileNameNoExt, DateTime LastWriteUtc, string[] Lines);
    private sealed record WorkspaceIndexSnapshot(DateTime BuiltAtUtc, List<IndexedFileEntry> Files);
    private readonly ConcurrentDictionary<string, WorkspaceIndexSnapshot> _indexCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".ico", ".webp", ".pdf", ".zip", ".dll", ".exe", ".pdb", ".db", ".sqlite", ".woff", ".woff2", ".ttf", ".pack", ".idx"
    };

    private static readonly Regex SymbolDeclRegex = new(
        @"\b(class|interface|record|struct|enum|function|def|const|let|var|export|public|private|protected|internal|async|Task)\b",
        RegexOptions.Compiled);

    public WorkspaceService(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public string ValidateAndResolvePath(string workspaceRoot, string relativeOrFullPath)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot))
        {
            throw new InvalidOperationException("No active workspace folder selected.");
        }

        var canonicalRoot = Path.GetFullPath(workspaceRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        string candidate;
        if (string.IsNullOrWhiteSpace(relativeOrFullPath) || relativeOrFullPath is "." or "/" or "\\")
        {
            candidate = canonicalRoot;
        }
        else if (Path.IsPathRooted(relativeOrFullPath))
        {
            candidate = Path.GetFullPath(relativeOrFullPath);
        }
        else
        {
            var normalizedRel = relativeOrFullPath.TrimStart('/', '\\');
            candidate = Path.GetFullPath(Path.Combine(canonicalRoot, normalizedRel));
        }

        var rootWithSep = canonicalRoot + Path.DirectorySeparatorChar;
        if (!string.Equals(candidate, canonicalRoot, StringComparison.OrdinalIgnoreCase) &&
            !candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException(
                $"Security Violation: Path '{relativeOrFullPath}' escapes workspace boundary '{canonicalRoot}'.");
        }

        return candidate;
    }

    public async Task<WorkspaceNode> GetWorkspaceTreeAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var fullRoot = ValidateAndResolvePath(workspaceRoot, ".");
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Workspace folder not found: {fullRoot}");
        }

        var settings = await _settingsService.GetSettingsAsync(ct);
        var ignoreMatcher = GitIgnoreMatcher.Load(fullRoot, settings.IgnoredDirectories);

        return BuildNodeRecursive(fullRoot, fullRoot, ignoreMatcher, depth: 0, maxDepth: 6);
    }

    private static WorkspaceNode BuildNodeRecursive(
        string rootPath,
        string currentDir,
        GitIgnoreMatcher ignoreMatcher,
        int depth,
        int maxDepth)
    {
        var dirInfo = new DirectoryInfo(currentDir);
        var rel = Path.GetRelativePath(rootPath, currentDir);
        if (rel == ".") rel = string.Empty;

        var node = new WorkspaceNode
        {
            Name = dirInfo.Name,
            RelativePath = rel.Replace('\\', '/'),
            IsDirectory = true
        };

        if (depth >= maxDepth)
        {
            return node;
        }

        try
        {
            foreach (var subDir in dirInfo.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                var subRel = Path.GetRelativePath(rootPath, subDir.FullName).Replace('\\', '/');
                if (ignoreMatcher.IsIgnored(subRel, isDirectory: true)) continue;
                node.Children.Add(BuildNodeRecursive(rootPath, subDir.FullName, ignoreMatcher, depth + 1, maxDepth));
            }

            foreach (var file in dirInfo.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                var fileRel = Path.GetRelativePath(rootPath, file.FullName).Replace('\\', '/');
                if (ignoreMatcher.IsIgnored(fileRel, isDirectory: false)) continue;
                node.Children.Add(new WorkspaceNode
                {
                    Name = file.Name,
                    RelativePath = fileRel,
                    IsDirectory = false,
                    SizeBytes = file.Length
                });
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Skip inaccessible OS folders
        }

        return node;
    }

    public async Task<string> ReadFileAsync(string workspaceRoot, string relativePath, CancellationToken ct = default)
    {
        var fullPath = ValidateAndResolvePath(workspaceRoot, relativePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"File not found: {relativePath}");
        }

        var info = new FileInfo(fullPath);
        if (info.Length > 2 * 1024 * 1024)
        {
            throw new InvalidOperationException($"File '{relativePath}' exceeds 2MB read limit.");
        }

        return await File.ReadAllTextAsync(fullPath, ct);
    }

    public async Task WriteFileDirectAsync(string workspaceRoot, string relativePath, string content, CancellationToken ct = default)
    {
        var fullPath = ValidateAndResolvePath(workspaceRoot, relativePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        await File.WriteAllTextAsync(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
        InvalidateWorkspaceCache(workspaceRoot);
    }

    public Task CreateDirectoryAsync(string workspaceRoot, string relativePath, CancellationToken ct = default)
    {
        var fullPath = ValidateAndResolvePath(workspaceRoot, relativePath);
        Directory.CreateDirectory(fullPath);
        InvalidateWorkspaceCache(workspaceRoot);
        return Task.CompletedTask;
    }

    public Task DeletePathAsync(string workspaceRoot, string relativePath, CancellationToken ct = default)
    {
        var fullPath = ValidateAndResolvePath(workspaceRoot, relativePath);
        var root = ValidateAndResolvePath(workspaceRoot, ".");
        if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Cannot delete workspace root folder.");
        }

        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
        else if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }
        InvalidateWorkspaceCache(workspaceRoot);
        return Task.CompletedTask;
    }

    public Task RenamePathAsync(string workspaceRoot, string oldRelativePath, string newRelativePath, CancellationToken ct = default)
    {
        var oldFull = ValidateAndResolvePath(workspaceRoot, oldRelativePath);
        var newFull = ValidateAndResolvePath(workspaceRoot, newRelativePath);
        var targetParent = Path.GetDirectoryName(newFull);
        if (!string.IsNullOrWhiteSpace(targetParent))
        {
            Directory.CreateDirectory(targetParent);
        }

        if (File.Exists(oldFull))
        {
            File.Move(oldFull, newFull, overwrite: false);
        }
        else if (Directory.Exists(oldFull))
        {
            Directory.Move(oldFull, newFull);
        }
        else
        {
            throw new FileNotFoundException($"Source path not found: {oldRelativePath}");
        }

        InvalidateWorkspaceCache(workspaceRoot);
        return Task.CompletedTask;
    }

    private void InvalidateWorkspaceCache(string workspaceRoot)
    {
        try
        {
            var canonical = ValidateAndResolvePath(workspaceRoot, ".");
            _indexCache.TryRemove(canonical, out _);
        }
        catch
        {
            // Ignore invalid workspace path
        }
    }

    public Task<List<CodeSearchHit>> SearchInWorkspaceAsync(
        string workspaceRoot,
        string query,
        int maxResults = 60,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return Task.FromResult(new List<CodeSearchHit>());
        return SearchManyInWorkspaceAsync(workspaceRoot, new[] { query }, maxResults, ct);
    }

    public async Task<List<CodeSearchHit>> SearchManyInWorkspaceAsync(
        string workspaceRoot,
        IReadOnlyList<string> queries,
        int maxResults = 30,
        CancellationToken ct = default)
    {
        var cleanQueries = (queries ?? Array.Empty<string>())
            .Where(q => !string.IsNullOrWhiteSpace(q))
            .Select(q => q.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (cleanQueries.Length == 0) return new List<CodeSearchHit>();

        var fullRoot = ValidateAndResolvePath(workspaceRoot, ".");
        if (!Directory.Exists(fullRoot)) return new List<CodeSearchHit>();

        var snapshot = await GetOrBuildWorkspaceIndexAsync(fullRoot, ct);

        var querySpecs = cleanQueries.Select(q =>
        {
            var tokens = q
                .Split(new[] { ' ', '\t', '/', '\\', '.', ',', ';', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return (Raw: q, Tokens: tokens.Length > 0 ? tokens : new[] { q });
        }).ToArray();

        var scoredHits = new List<(int Score, CodeSearchHit Hit)>();

        // Single pass across the indexed workspace files for ALL queries simultaneously!
        foreach (var entry in snapshot.Files)
        {
            ct.ThrowIfCancellationRequested();

            int maxPathBonus = 0;
            foreach (var spec in querySpecs)
            {
                int pb = 0;
                if (string.Equals(entry.FileNameNoExt, spec.Raw, StringComparison.OrdinalIgnoreCase))
                    pb += 60;
                else if (entry.RelativePath.Contains(spec.Raw, StringComparison.OrdinalIgnoreCase))
                    pb += 25;
                else
                    pb += spec.Tokens.Count(t => entry.RelativePath.Contains(t, StringComparison.OrdinalIgnoreCase)) * 10;

                if (pb > maxPathBonus) maxPathBonus = pb;
            }

            int perFileCount = 0;
            for (int i = 0; i < entry.Lines.Length; i++)
            {
                var line = entry.Lines[i];
                int bestLineScore = 0;
                string? matchedRaw = null;

                foreach (var spec in querySpecs)
                {
                    int ls = 0;
                    if (line.Contains(spec.Raw, StringComparison.Ordinal))
                        ls += 45;
                    else if (line.Contains(spec.Raw, StringComparison.OrdinalIgnoreCase))
                        ls += 30;
                    else if (spec.Tokens.Length > 1)
                    {
                        int matchedTokens = spec.Tokens.Count(t => line.Contains(t, StringComparison.OrdinalIgnoreCase));
                        if (matchedTokens >= Math.Max(2, (spec.Tokens.Length + 1) / 2))
                            ls += matchedTokens * 9;
                    }

                    if (ls > bestLineScore)
                    {
                        bestLineScore = ls;
                        matchedRaw = spec.Raw;
                    }
                }

                if (bestLineScore == 0) continue;

                if (SymbolDeclRegex.IsMatch(line))
                    bestLineScore += 35;

                if (matchedRaw is not null && ContainsWholeIdentifier(line, matchedRaw))
                    bestLineScore += 18;

                var preview = line.Trim();
                if (preview.Length > 180) preview = preview[..180] + "...";

                scoredHits.Add((
                    bestLineScore + maxPathBonus,
                    new CodeSearchHit
                    {
                        RelativePath = entry.RelativePath,
                        LineNumber = i + 1,
                        LinePreview = preview
                    }));

                perFileCount++;
                if (perFileCount >= 12) break;
            }

            if (perFileCount == 0 && maxPathBonus >= 25)
            {
                var firstLine = entry.Lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? "(file match)";
                if (firstLine.Length > 180) firstLine = firstLine[..180] + "...";
                scoredHits.Add((
                    maxPathBonus,
                    new CodeSearchHit
                    {
                        RelativePath = entry.RelativePath,
                        LineNumber = 1,
                        LinePreview = firstLine
                    }));
            }
        }

        return scoredHits
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Hit.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Hit.LineNumber)
            .Take(maxResults)
            .Select(x => x.Hit)
            .ToList();
    }

    private async Task<WorkspaceIndexSnapshot> GetOrBuildWorkspaceIndexAsync(string fullRoot, CancellationToken ct)
    {
        var settings = await _settingsService.GetSettingsAsync(ct);
        var ignoreMatcher = GitIgnoreMatcher.Load(fullRoot, settings.IgnoredDirectories);

        if (_indexCache.TryGetValue(fullRoot, out var cached) &&
            (DateTime.UtcNow - cached.BuiltAtUtc) < TimeSpan.FromSeconds(4))
        {
            return cached;
        }

        // Reuse unchanged file line arrays from previous cache entry by LastWriteTimeUtc!
        var previousByPath = cached?.Files.ToDictionary(f => f.RelativePath, StringComparer.OrdinalIgnoreCase);
        var entries = new List<IndexedFileEntry>();

        foreach (var file in EnumerateWorkspaceTextFiles(fullRoot, ignoreMatcher))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var relPath = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
                var lastWrite = File.GetLastWriteTimeUtc(file);

                if (previousByPath is not null &&
                    previousByPath.TryGetValue(relPath, out var prevEntry) &&
                    prevEntry.LastWriteUtc == lastWrite)
                {
                    entries.Add(prevEntry);
                    continue;
                }

                var lines = await File.ReadAllLinesAsync(file, ct);
                entries.Add(new IndexedFileEntry(
                    relPath,
                    Path.GetFileNameWithoutExtension(relPath),
                    lastWrite,
                    lines));
            }
            catch
            {
                // Skip unreadable file
            }
        }

        var snapshot = new WorkspaceIndexSnapshot(DateTime.UtcNow, entries);
        _indexCache[fullRoot] = snapshot;
        return snapshot;
    }

    private static bool ContainsWholeIdentifier(string line, string query)
    {
        int idx = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        bool leftOk = idx == 0 || !char.IsLetterOrDigit(line[idx - 1]);
        int rightIdx = idx + query.Length;
        bool rightOk = rightIdx >= line.Length || !char.IsLetterOrDigit(line[rightIdx]);
        return leftOk && rightOk;
    }

    private static IEnumerable<string> EnumerateWorkspaceTextFiles(string rootDir, GitIgnoreMatcher ignoreMatcher)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (var d in subDirs)
            {
                var relDir = Path.GetRelativePath(rootDir, d).Replace('\\', '/');
                if (!ignoreMatcher.IsIgnored(relDir, isDirectory: true))
                {
                    stack.Push(d);
                }
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current);
            }
            catch
            {
                continue;
            }

            foreach (var f in files)
            {
                var ext = Path.GetExtension(f);
                if (BinaryExtensions.Contains(ext)) continue;
                var relFile = Path.GetRelativePath(rootDir, f).Replace('\\', '/');
                if (ignoreMatcher.IsIgnored(relFile, isDirectory: false)) continue;

                var fi = new FileInfo(f);
                if (fi.Length <= 512 * 1024)
                {
                    yield return f;
                }
            }
        }
    }

    public string ComputeSha256(string content)
    {
        var normalized = (content ?? string.Empty).Replace("\r\n", "\n");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash);
    }

    private sealed class GitIgnoreMatcher
    {
        private readonly HashSet<string> _ignoredSegments;
        private readonly List<Regex> _gitignorePatterns;

        private GitIgnoreMatcher(HashSet<string> ignoredSegments, List<Regex> gitignorePatterns)
        {
            _ignoredSegments = ignoredSegments;
            _gitignorePatterns = gitignorePatterns;
        }

        public static GitIgnoreMatcher Load(string workspaceRoot, IEnumerable<string> configuredIgnoredDirs)
        {
            var segments = new HashSet<string>(configuredIgnoredDirs, StringComparer.OrdinalIgnoreCase);
            var regexes = new List<Regex>();

            var gitignorePath = Path.Combine(workspaceRoot, ".gitignore");
            if (File.Exists(gitignorePath))
            {
                try
                {
                    foreach (var raw in File.ReadAllLines(gitignorePath))
                    {
                        var line = raw.Trim();
                        if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith('!'))
                            continue;

                        var clean = line.Replace('\\', '/').Trim('/');
                        if (string.IsNullOrEmpty(clean)) continue;

                        // Simple folder/file name without wildcards or slashes
                        if (!clean.Contains('/') && !clean.Contains('*') && !clean.Contains('?'))
                        {
                            segments.Add(clean);
                            continue;
                        }

                        var rxPattern = "^" + Regex.Escape(clean)
                            .Replace(@"\*\*", ".*")
                            .Replace(@"\*", "[^/]*")
                            .Replace(@"\?", "[^/]") + "(/.*)?$";
                        if (!line.StartsWith('/'))
                        {
                            rxPattern = "(^|/)" + Regex.Escape(clean)
                                .Replace(@"\*\*", ".*")
                                .Replace(@"\*", "[^/]*")
                                .Replace(@"\?", "[^/]") + "(/.*)?$";
                        }

                        regexes.Add(new Regex(rxPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled));
                    }
                }
                catch
                {
                    // Ignore malformed .gitignore lines
                }
            }

            return new GitIgnoreMatcher(segments, regexes);
        }

        public bool IsIgnored(string relativePath, bool isDirectory)
        {
            var normalized = relativePath.Replace('\\', '/').Trim('/');
            if (string.IsNullOrEmpty(normalized)) return false;

            foreach (var part in normalized.Split('/'))
            {
                if (_ignoredSegments.Contains(part)) return true;
            }

            foreach (var rx in _gitignorePatterns)
            {
                if (rx.IsMatch(normalized)) return true;
            }

            return false;
        }
    }
}
