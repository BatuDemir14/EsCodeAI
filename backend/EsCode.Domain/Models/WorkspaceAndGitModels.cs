namespace EsCode.Domain.Models;

public sealed class WorkspaceNode
{
    public string Name { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public long SizeBytes { get; set; }
    public string? GitStatus { get; set; } // M, A, D, U, etc.
    public bool HasPendingDiff { get; set; }
    public List<WorkspaceNode> Children { get; set; } = new();
}

public sealed class CodeSearchHit
{
    public string RelativePath { get; set; } = string.Empty;
    public int LineNumber { get; set; }
    public string LinePreview { get; set; } = string.Empty;
}

public sealed class GitStatusSummary
{
    public bool IsGitRepo { get; set; }
    public string CurrentBranch { get; set; } = string.Empty;
    public int Ahead { get; set; }
    public int Behind { get; set; }
    public List<GitChangedFile> Changes { get; set; } = new();
    public List<string> Branches { get; set; } = new();
    public List<GitCommitSummary> RecentCommits { get; set; } = new();
}

public sealed class GitChangedFile
{
    public string RelativePath { get; set; } = string.Empty;
    public string IndexStatus { get; set; } = " ";
    public string WorkTreeStatus { get; set; } = " ";
    public bool IsStaged => IndexStatus is not (" " or "?" or "");
    public string DisplayStatus => $"{IndexStatus}{WorkTreeStatus}".Trim();
}

public sealed class GitCommitSummary
{
    public string Hash { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string RelativeDate { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class TerminalCommandResult
{
    public int ExitCode { get; set; }
    public string StdOut { get; set; } = string.Empty;
    public string StdErr { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public bool TimedOut { get; set; }
}
