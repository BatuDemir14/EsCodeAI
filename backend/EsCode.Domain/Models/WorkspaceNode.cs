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
