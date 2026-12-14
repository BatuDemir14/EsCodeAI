using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class AgentSkill
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SlashCommand { get; set; } = string.Empty; // e.g., "solid-api", "unit-test", "code-review"
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string InstructionsMarkdown { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}
