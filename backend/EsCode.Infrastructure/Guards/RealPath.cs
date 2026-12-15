namespace EsCode.Infrastructure.Guards;

/// <summary>
/// Resolves symbolic links in every existing component of a path (issue #52), so protection rules and the
/// new-vs-existing check see the file that would really be written. Null when the path cannot be resolved.
/// </summary>
internal static class RealPath
{
    private const int MaxLinks = 40;

    public static string? Resolve(string fullPath)
    {
        try
        {
            var full = Path.GetFullPath(fullPath);
            var root = Path.GetPathRoot(full) ?? string.Empty;
            var pending = new Queue<string>(full[root.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries));
            var current = root;
            int links = 0;
            while (pending.Count > 0)
            {
                var next = Path.Combine(current, pending.Dequeue());
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                if (info.LinkTarget is not null)
                {
                    if (++links > MaxLinks) return null;
                    var target = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                                 ?? Path.GetFullPath(Path.Combine(current, info.LinkTarget));
                    var rest = pending.ToArray();
                    var restarted = Path.GetFullPath(rest.Length == 0 ? target : Path.Combine([target, .. rest]));
                    var restartRoot = Path.GetPathRoot(restarted) ?? string.Empty;
                    pending = new Queue<string>(restarted[restartRoot.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries));
                    current = restartRoot;
                    continue;
                }
                current = next;
            }
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>True when something (a file, a folder or a link, even a dangling one) is at the path.</summary>
    public static bool Exists(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;
        }
    }

    /// <summary>
    /// The real path of <paramref name="fullPath"/> relative to the real workspace root, with forward slashes; null when
    /// it cannot be resolved or lies outside the root (a symlink pointing out of the workspace).
    /// </summary>
    public static string? RelativeToRoot(string rootPath, string fullPath)
    {
        var realRoot = Resolve(rootPath);
        var real = Resolve(fullPath);
        if (realRoot is null || real is null) return null;
        var relative = Path.GetRelativePath(realRoot, real).Replace('\\', '/');
        return relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative;
    }
}
