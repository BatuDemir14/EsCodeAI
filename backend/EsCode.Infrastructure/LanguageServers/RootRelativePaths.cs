namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Maps a path reported by a server to a path relative to a workspace root. Paths outside the root (other
/// projects, the SDK, node_modules of another folder) map to null and are dropped. Symbolic links are resolved
/// on both sides, so a root under <c>/var/…</c> matches a server that reports <c>/private/var/…</c> (macOS).
/// </summary>
public static class RootRelativePaths
{
    public static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Forward-slash path relative to <paramref name="rootPath"/>, or null when outside it.</summary>
    public static string? Relative(string rootPath, string path)
    {
        var direct = RelativeOrNull(rootPath, path);
        if (direct is not null) return direct;
        return RelativeOrNull(Resolve(rootPath), Resolve(path));
    }

    /// <summary>A comparable key of a root path (full, no trailing separator, case-folded where paths ignore case).</summary>
    public static string Key(string rootPath)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        return OperatingSystem.IsLinux() ? full : full.ToUpperInvariant();
    }

    private static string? RelativeOrNull(string rootPath, string path)
    {
        string root, full;
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!full.StartsWith(root, PathComparison)) return null;
        if (full.Length > root.Length && full[root.Length] != Path.DirectorySeparatorChar && full[root.Length] != Path.AltDirectorySeparatorChar)
        {
            return null;
        }

        var relative = full[root.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return relative.Length == 0 ? null : relative.Replace('\\', '/');
    }

    /// <summary>The path with every symbolic link along it resolved (the parts that exist).</summary>
    public static string Resolve(string path) => Resolve(path, depth: 0);

    private static string Resolve(string path, int depth)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var current = Path.GetPathRoot(full) ?? string.Empty;
            foreach (var segment in full[current.Length..].Split(
                         [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                var next = Path.Combine(current, segment);
                FileSystemInfo? info = Directory.Exists(next) ? new DirectoryInfo(next) : File.Exists(next) ? new FileInfo(next) : null;
                if (info?.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                {
                    // The target may itself sit below another link (e.g. /var -> /private/var on macOS).
                    next = depth < 8 ? Resolve(target.FullName, depth + 1) : target.FullName;
                }
                current = next;
            }
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return path;
        }
    }
}
