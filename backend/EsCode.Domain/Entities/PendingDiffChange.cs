using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class PendingDiffChange
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? SessionId { get; set; }
    /// <summary>Absolute path of the workspace root the file belongs to.</summary>
    public string WorkspacePath { get; set; } = string.Empty;
    public string? WorkspaceId { get; set; }
    public string? RootId { get; set; }
    public string? RootName { get; set; }
    public string RelativePath { get; set; } = string.Empty;
    public bool IsNewFile { get; set; }
    public string OriginalContent { get; set; } = string.Empty;
    public string ProposedContent { get; set; } = string.Empty;
    public string OriginalSha256 { get; set; } = string.Empty;
    public string ProposedSha256 { get; set; } = string.Empty;
    public string UnifiedDiff { get; set; } = string.Empty;
    public int AddedLines { get; set; }
    public int RemovedLines { get; set; }
    public DiffReviewStatus Status { get; set; } = DiffReviewStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
