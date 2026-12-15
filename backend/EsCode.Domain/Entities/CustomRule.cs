using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class CustomRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Scope { get; set; } = "global"; // global | project | glob
    public string? GlobPattern { get; set; }
    public string Content { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}
