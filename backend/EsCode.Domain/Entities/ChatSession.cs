using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class ChatSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New Chat";
    public string WorkspacePath { get; set; } = string.Empty;
    /// <summary>The workspace this session belongs to; null for sessions that were never bound to one.</summary>
    public string? WorkspaceId { get; set; }
    public string ActiveModeId { get; set; } = "agent";
    /// <summary>Permission mode of the session (see <see cref="PermissionModes"/>); null until set, then the settings default applies.</summary>
    public string? PermissionMode { get; set; }
    public string? ProviderId { get; set; }
    public string? ModelId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ChatMessage> Messages { get; set; } = new();
}
