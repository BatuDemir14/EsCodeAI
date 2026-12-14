namespace EsCode.Application.Services.Rules;

/// <summary>
/// Git's own files (<c>.git</c> as a folder or a worktree pointer file, at any depth) are never written by the agent's
/// file tools: changing them could point Git at configuration that runs programs. Every path segment is split on
/// <c>:</c> (NTFS streams such as <c>.git::$DATA</c>) and each part compared ignoring case, trailing dots and spaces
/// (Windows treats <c>.git.</c> and <c>.git </c> as <c>.git</c>), and against the short names <c>GIT~1</c>…<c>GIT~9</c>.
/// On Windows a segment holding <c>:</c> is refused outright. The real path is checked too, so a link to <c>.git</c>
/// does not get around the rule.
/// </summary>
public static class GitMetadataPath
{
    public const string RefusalMessage = "Git meta verisi (.git) ajanın dosya araçlarıyla değiştirilemez.";

    /// <summary>True when any segment of the (relative) path names Git metadata.</summary>
    public static bool IsGitMetadata(string relativePath) => IsGitMetadata(relativePath, OperatingSystem.IsWindows());

    /// <summary>Same as <see cref="IsGitMetadata(string)"/>, with the Windows rule chosen by the caller (tests).</summary>
    public static bool IsGitMetadata(string relativePath, bool windowsRules)
    {
        if (string.IsNullOrEmpty(relativePath)) return false;
        var segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (windowsRules && segment.Contains(':') && !(i == 0 && IsDriveLetter(segment))) return true;
            foreach (var part in segment.Split(':'))
            {
                if (IsGitName(part)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True when the target, with links in its existing parents resolved, lies in or is Git metadata below
    /// <paramref name="root"/>: a link named <c>link</c> pointing at <c>.git</c> makes <c>link/config</c> Git metadata.
    /// </summary>
    public static bool ResolvesIntoGitMetadata(string root, string fullPath)
    {
        var realRoot = WorkspacePathGuard.ResolveRealPath(root) ?? root;
        var existing = fullPath;
        var rest = new Stack<string>();
        while (!string.IsNullOrEmpty(existing) && !File.Exists(existing) && !Directory.Exists(existing))
        {
            rest.Push(Path.GetFileName(existing));
            existing = Path.GetDirectoryName(existing);
        }
        if (string.IsNullOrEmpty(existing)) return false;

        var real = WorkspacePathGuard.ResolveRealPath(existing);
        if (real is null) return true; // a broken or looping link: refuse rather than guess
        var resolved = rest.Aggregate(real, Path.Combine);
        var relative = WorkspacePathGuard.IsInside(realRoot, resolved) ? Path.GetRelativePath(realRoot, resolved) : resolved;
        return IsGitMetadata(relative);
    }

    private static bool IsGitName(string part)
    {
        var name = part.TrimEnd('.', ' ');
        if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) return true;
        return name.Length == 5 && name.StartsWith("git~", StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(name[4]);
    }

    private static bool IsDriveLetter(string segment) => segment.Length == 2 && char.IsAsciiLetter(segment[0]) && segment[1] == ':';
}
