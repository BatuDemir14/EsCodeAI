using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class ModeProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public AgentModeType ModeType { get; set; }
    public ToolPermissionFlags Permissions { get; set; }
    public string SystemPrompt { get; set; } = string.Empty;
    public string? PreferredProviderId { get; set; }
    public string? PreferredModelId { get; set; }
    public bool IsBuiltIn { get; set; } = true;
    public string Shortcut { get; set; } = string.Empty;
}
