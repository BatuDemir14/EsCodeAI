using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IChatRepository
{
    Task<List<ChatSession>> GetSessionsAsync(string? workspacePath = null, CancellationToken ct = default);
    Task<List<ChatSession>> GetSessionsForWorkspaceAsync(string workspaceId, CancellationToken ct = default);
    Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken ct = default);
    Task<ChatSession> CreateOrUpdateSessionAsync(ChatSession session, CancellationToken ct = default);
    Task AppendMessageAsync(ChatMessage message, CancellationToken ct = default);

    /// <summary>
    /// Stores only the permission mode of a session (issue #55); its updated time is left alone, so the history order
    /// does not change. False when the session does not exist.
    /// </summary>
    Task<bool> SetPermissionModeAsync(string sessionId, string? permissionMode, CancellationToken ct = default);

    /// <summary>
    /// Stores <paramref name="summary"/> and rewrites <paramref name="compactedMessages"/> (already flagged
    /// as compacted) in one transaction. No message is deleted.
    /// </summary>
    Task ApplyCompactionAsync(ChatMessage summary, IReadOnlyCollection<ChatMessage> compactedMessages, CancellationToken ct = default);

    /// <summary>
    /// Rewinds a session in one transaction: deletes <paramref name="deletedMessageIds"/> and rewrites
    /// <paramref name="updatedMessages"/> (kept messages whose compaction flag changed).
    /// </summary>
    Task ApplyRewindAsync(
        string sessionId,
        IReadOnlyCollection<string> deletedMessageIds,
        IReadOnlyCollection<ChatMessage> updatedMessages,
        CancellationToken ct = default);

    Task DeleteSessionAsync(string sessionId, CancellationToken ct = default);
}
