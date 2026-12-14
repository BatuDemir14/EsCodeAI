using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Asks the user before an MCP tool runs, unless the user set the tool to "always" or allowed it for this chat
/// session. Without a connected chat stream nobody can answer, and the call is refused.
/// </summary>
internal sealed class McpApprovalGate
{
    private const int MaxArgumentPreviewChars = 2_000;

    private readonly ITerminalApprovalService _approvals;
    private readonly ConcurrentDictionary<(string Session, string Tool), bool> _sessionApprovals = new();

    public McpApprovalGate(ITerminalApprovalService approvals)
    {
        _approvals = approvals;
    }

    /// <summary>Null when the call may run; otherwise the decision that stopped it.</summary>
    public async Task<TerminalApprovalDecision?> AuthorizeAsync(
        McpToolBinding binding,
        string argumentsJson,
        string? sessionId,
        Func<McpToolPolicy, Task> persistAlways,
        CancellationToken ct)
    {
        var policy = binding.Runtime.Definition.PolicyFor(binding.ToolName);
        if (policy.Approval == McpToolPolicy.Always) return null;
        if (sessionId is not null && _sessionApprovals.ContainsKey((sessionId, binding.ExposedName))) return null;

        var preview = string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson.Trim();
        if (preview.Length > MaxArgumentPreviewChars) preview = preview[..MaxArgumentPreviewChars] + " …";
        var decision = await _approvals.RequestApprovalAsync(
            sessionId,
            PendingTerminalApprovalDto.KindMcp,
            $"{binding.ExposedName} {preview}",
            binding.ServerName,
            $"Ajan '{binding.ServerName}' MCP sunucusunun '{binding.ToolName}' aracını çalıştırmak için onayınızı bekliyor.",
            ct);

        switch (decision)
        {
            case TerminalApprovalDecision.ApproveOnce:
                return null;
            case TerminalApprovalDecision.ApproveForSession:
                if (sessionId is not null) _sessionApprovals[(sessionId, binding.ExposedName)] = true;
                return null;
            case TerminalApprovalDecision.ApproveAndAllowAlways:
                await persistAlways(new McpToolPolicy { Approval = McpToolPolicy.Always, ReadOnly = policy.ReadOnly });
                return null;
            default:
                return decision;
        }
    }
}
