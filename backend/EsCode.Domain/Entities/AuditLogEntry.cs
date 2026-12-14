using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class AuditLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Category { get; set; } = string.Empty; // ToolBroker, DiffReview, Git, Terminal, Security
    public string Action { get; set; } = string.Empty;
    public string ModeId { get; set; } = string.Empty;
    public bool Allowed { get; set; }
    public string Details { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
