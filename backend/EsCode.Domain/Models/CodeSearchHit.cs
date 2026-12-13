namespace EsCode.Domain.Models;

public sealed class CodeSearchHit
{
    public string RelativePath { get; set; } = string.Empty;
    public int LineNumber { get; set; }
    public string LinePreview { get; set; } = string.Empty;
}
