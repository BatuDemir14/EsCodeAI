namespace EsCode.Domain.Models;

public sealed class GitCommitSummary
{
    public string Hash { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string RelativeDate { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
