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

    /// <summary>
    /// Asks for a guarded approval (kind <c>edit</c> or <c>delete</c>, issue #52) and shows why. Callers treat every
    /// approving answer as a one-time approval. Without a connected chat stream the answer is <c>Reject</c>.
    /// </summary>
    Task<TerminalApprovalDecision> RequestGuardedApprovalAsync(
        string? sessionId,
        string kind,
        string subject,
        string detail,
        string reason,
        ApprovalGuardInfo guard,
        CancellationToken ct = default) =>
        RequestApprovalAsync(sessionId, kind, subject, detail, reason, ct);

    bool ResolveApproval(string approvalId, TerminalApprovalDecision decision);
}
