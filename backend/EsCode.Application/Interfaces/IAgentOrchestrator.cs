using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IAgentOrchestrator
{
    IAsyncEnumerable<AgentStreamEvent> RunChatTurnAsync(ChatTurnRequest request, CancellationToken ct = default);
    Task<InlineEditResponse> RunInlineEditAsync(InlineEditRequest request, CancellationToken ct = default);
    Task<string> GenerateCommitMessageAsync(string workspaceRoot, string? providerId = null, string? modelId = null, CancellationToken ct = default);
}
