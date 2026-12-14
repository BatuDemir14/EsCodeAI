using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// Stands in for the user at the application's terminal approval prompt during a benchmark run: answers each
/// request with the <see cref="BenchmarkApprovalPolicy"/> (approve once, or reject) and records the decision.
/// </summary>
public sealed class ApprovalResponder
{
    private readonly ITerminalApprovalService _approvals;
    private readonly BenchmarkApprovalPolicy _policy;
    private readonly List<string> _denied = new();
    private int _approved;

    public ApprovalResponder(ITerminalApprovalService approvals, BenchmarkApprovalPolicy policy)
    {
        _approvals = approvals;
        _policy = policy;
    }

    public int Requested => Approved + Denied;

    public int Approved => Volatile.Read(ref _approved);

    public int Denied
    {
        get { lock (_denied) { return _denied.Count; } }
    }

    /// <summary>The denied command lines, in request order.</summary>
    public IReadOnlyList<string> DeniedCommands
    {
        get { lock (_denied) { return _denied.ToList(); } }
    }

    /// <summary>Starts answering the approval requests of a chat session until the result is disposed.</summary>
    public IDisposable Attach(string sessionId) => _approvals.RegisterSessionListener(sessionId, Answer);

    private void Answer(PendingTerminalApprovalDto request)
    {
        // Guarded edits (issue #52) are a user's call about file content, not a command: the stand-in never approves them.
        if (request.Kind != PendingTerminalApprovalDto.KindEdit && _policy.IsAllowed(request.Command, out _))
        {
            Interlocked.Increment(ref _approved);
            _approvals.ResolveApproval(request.ApprovalId, TerminalApprovalDecision.ApproveOnce);
            return;
        }

        lock (_denied)
        {
            _denied.Add(request.Command);
        }
        _approvals.ResolveApproval(request.ApprovalId, TerminalApprovalDecision.Reject);
    }
}
