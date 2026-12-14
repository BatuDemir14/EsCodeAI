using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ITerminalApprovalService
{
    bool RequiresApproval(string commandLine, AppSettings settings);
    IDisposable RegisterSessionListener(string sessionId, Action<PendingTerminalApprovalDto> onApprovalRequested);
    Task<TerminalApprovalDecision> RequestApprovalAsync(
        string? sessionId,
        string workingDirectory,
        string commandLine,
        string reason,
        CancellationToken ct = default);
    /// <summary>Same as <see cref="RequestApprovalAsync"/> for another kind of request (see <see cref="PendingTerminalApprovalDto.Kind"/>).</summary>
    Task<TerminalApprovalDecision> RequestApprovalAsync(
        string? sessionId,
        string kind,
        string subject,
        string detail,
        string reason,
        CancellationToken ct = default) =>
        RequestApprovalAsync(sessionId, detail, subject, reason, ct);

    bool ResolveApproval(string approvalId, TerminalApprovalDecision decision);
}
