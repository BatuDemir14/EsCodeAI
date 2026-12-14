using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class McpServerConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Transport { get; set; } = "stdio"; // stdio | http
    public string CommandOrUrl { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}
