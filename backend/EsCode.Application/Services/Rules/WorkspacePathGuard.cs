namespace EsCode.Application.Services.Rules;

/// <summary>Resolves symbolic links so a path can be checked against the real workspace root.</summary>
public static class WorkspacePathGuard
{
    private const int MaxLinkDepth = 16;

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// The path with every symbolic link in it (in any segment) resolved, or null when it does not exist,
    /// a link is broken, or links are nested too deeply.
    /// </summary>
    public static string? ResolveRealPath(string path) => ResolveRealPath(path, 0);

    /// <summary>True when <paramref name="realPath"/> is the root itself or lies below it. Both must be real paths.</summary>
    public static bool IsInside(string realRoot, string realPath)
    {
        var root = realRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (realPath.Equals(root, PathComparison)) return true;
        return realPath.StartsWith(root + Path.DirectorySeparatorChar, PathComparison);
    }

    private static string? ResolveRealPath(string path, int depth)
    {
        if (depth > MaxLinkDepth || string.IsNullOrWhiteSpace(path)) return null;

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var current = Path.GetPathRoot(full) ?? string.Empty;
        var segments = full[current.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            try
            {
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (info.LinkTarget is not null)
                {
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null) return null;
                    var resolved = ResolveRealPath(target.FullName, depth + 1);
                    if (resolved is null) return null;
                    current = resolved;
                }
                else if (!info.Exists)
                {
                    return null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return current;
    }
}
