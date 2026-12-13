using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class AgentJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? ParentJobId { get; set; }
    public string? SessionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string TaskPrompt { get; set; } = string.Empty;
    public string ModeId { get; set; } = "agent";
    public string ModelId { get; set; } = string.Empty;
    public AgentTaskStatus Status { get; set; } = AgentTaskStatus.Pending;
    public string ResultSummary { get; set; } = string.Empty;
    public List<string> Logs { get; set; } = new();
    public List<string> ModifiedFiles { get; set; } = new();
    public int TotalTokens { get; set; }
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}
