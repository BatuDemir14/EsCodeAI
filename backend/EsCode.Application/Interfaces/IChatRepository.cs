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
    Task DeleteSessionAsync(string sessionId, CancellationToken ct = default);
}
