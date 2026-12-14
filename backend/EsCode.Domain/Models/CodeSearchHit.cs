namespace EsCode.Domain.Models;

public sealed class CodeSearchHit
{
    /// <summary>Set when the search ran over a workspace with roots; null for a plain folder search.</summary>
    public string? RootId { get; set; }
    public string? RootName { get; set; }
    public string RelativePath { get; set; } = string.Empty;
    public int LineNumber { get; set; }
    public string LinePreview { get; set; } = string.Empty;
}
