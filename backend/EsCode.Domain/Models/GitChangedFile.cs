namespace EsCode.Domain.Models;

public sealed class GitChangedFile
{
    public string RelativePath { get; set; } = string.Empty;
    public string IndexStatus { get; set; } = " ";
    public string WorkTreeStatus { get; set; } = " ";
    public bool IsStaged => IndexStatus is not (" " or "?" or "");
    public string DisplayStatus => $"{IndexStatus}{WorkTreeStatus}".Trim();
}
