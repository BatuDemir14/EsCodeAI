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

    /// <summary><c>user</c>: stored in the application database; <c>workspace</c>: a <c>SKILL.md</c> file of the open project.</summary>
    public string Source { get; set; } = "user";

    /// <summary>Workspace-relative path of the <c>SKILL.md</c> file (forward slashes); null for stored skills.</summary>
    public string? FilePath { get; set; }
}
