namespace EsCode.Application.Services.Rules;

/// <summary>
/// Git's own files (<c>.git</c> as a folder or a worktree pointer file, at any depth) are never written by the agent's
/// file tools: changing them could point Git at configuration that runs programs. Compared per path segment, ignoring
/// case, trailing dots and spaces (Windows treats <c>.git.</c> as <c>.git</c>), and the short name <c>GIT~1</c>.
/// </summary>
public static class GitMetadataPath
{
    public static bool IsGitMetadata(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath)) return false;
        foreach (var segment in relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            var name = segment.TrimEnd('.', ' ');
            if (name.Equals(".git", StringComparison.OrdinalIgnoreCase) || name.Equals("git~1", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public const string RefusalMessage = "Git meta verisi (.git) ajanın dosya araçlarıyla değiştirilemez.";
}
