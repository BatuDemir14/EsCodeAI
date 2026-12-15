namespace EsCode.Infrastructure.Guards;

/// <summary>
/// Detects a write that would create or change a git directory layout outside <c>.git</c> (issue #52): a folder with a
/// <c>HEAD</c> file next to <c>config</c>, <c>objects</c> or <c>refs</c> is a git directory git could be pointed at (or
/// discover as a bare repository). Writing <c>HEAD</c> itself, or <c>config</c>/<c>packed-refs</c>/<c>commondir</c>/<c>gitdir</c>
/// or anything under <c>objects/</c>, <c>refs/</c>, <c>hooks/</c>, <c>info/</c> of a folder that has (or would get) such a layout, is refused.
/// </summary>
internal static class GitLayout
{
    private static readonly HashSet<string> TopFiles = new(StringComparer.OrdinalIgnoreCase) { "config", "config.worktree", "packed-refs", "commondir", "gitdir", "index" };
    private static readonly HashSet<string> TopFolders = new(StringComparer.OrdinalIgnoreCase) { "objects", "refs", "hooks", "info" };

    public static bool WouldFormGitDirectory(string fullPath)
    {
        var name = Path.GetFileName(fullPath);
        var parent = Path.GetDirectoryName(fullPath);
        if (parent is null) return false;
        if (name.Equals("HEAD", StringComparison.OrdinalIgnoreCase)) return true;
        if (TopFiles.Contains(name) && LooksLikeGitDir(parent)) return true;

        // objects/…, refs/…, hooks/…, info/… below a folder that is a git directory.
        for (var dir = new DirectoryInfo(parent); dir?.Parent is not null; dir = dir.Parent)
        {
            if (TopFolders.Contains(dir.Name) && LooksLikeGitDir(dir.Parent.FullName)) return true;
        }
        return false;
    }

    private static bool LooksLikeGitDir(string folder) =>
        File.Exists(Path.Combine(folder, "HEAD")) &&
        (File.Exists(Path.Combine(folder, "config")) || Directory.Exists(Path.Combine(folder, "objects")) || Directory.Exists(Path.Combine(folder, "refs")));
}
