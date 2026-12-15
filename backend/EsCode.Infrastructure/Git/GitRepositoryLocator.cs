namespace EsCode.Infrastructure.Git;

/// <summary>
/// Finds the repository of a folder the way git does (walking up to a <c>.git</c> folder, or a <c>.git</c> file with a
/// <c>gitdir:</c> pointer), without running git, so the app can pin <c>GIT_DIR</c>/<c>GIT_WORK_TREE</c> and read the
/// repository config before git itself runs (issue #52). Null when there is none.
/// </summary>
internal static class GitRepositoryLocator
{
    public static GitRepositoryLocation? Find(string folder)
    {
        try
        {
            for (var dir = new DirectoryInfo(Path.GetFullPath(folder)); dir is not null; dir = dir.Parent)
            {
                var dotGit = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(dotGit)) return Located(dotGit, dir.FullName);
                if (File.Exists(dotGit))
                {
                    var line = File.ReadLines(dotGit).FirstOrDefault() ?? string.Empty;
                    if (!line.StartsWith("gitdir:", StringComparison.Ordinal)) return null;
                    var target = line["gitdir:".Length..].Trim();
                    var gitDir = Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(dir.FullName, target));
                    return Directory.Exists(gitDir) ? Located(gitDir, dir.FullName) : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        return null;
    }

    /// <summary>The location for an explicitly given git directory (a background job's <c>GIT_DIR</c>) and work tree.</summary>
    public static GitRepositoryLocation FromGitDir(string gitDir, string workTree) => Located(Path.GetFullPath(gitDir), Path.GetFullPath(workTree));

    private static GitRepositoryLocation Located(string gitDir, string workTree)
    {
        var commonDir = gitDir;
        var commonFile = Path.Combine(gitDir, "commondir");
        if (File.Exists(commonFile))
        {
            var target = File.ReadAllText(commonFile).Trim();
            commonDir = Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(gitDir, target));
        }
        return new GitRepositoryLocation(gitDir, commonDir, workTree);
    }
}
