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

    private readonly WorkspaceSearchIndex _searchIndex;

    public WorkspaceService(ISettingsService settingsService)
    {
        _settingsService = settingsService;
        _searchIndex = new WorkspaceSearchIndex(settingsService);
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
            _searchIndex.Invalidate(canonical);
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

        return await _searchIndex.SearchAsync(fullRoot, cleanQueries, maxResults, ct);
    }

    public string ComputeSha256(string content)
    {
        var normalized = (content ?? string.Empty).Replace("\r\n", "\n");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash);
    }
}
