namespace EsCode.Domain.Models;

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
