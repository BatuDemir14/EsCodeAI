using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services;

public sealed class TerminalApprovalService : ITerminalApprovalService
{
    private readonly ITerminalService _terminalService;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<TerminalApprovalDecision>> _pendingApprovals = new();
    private readonly ConcurrentDictionary<string, Action<PendingTerminalApprovalDto>> _sessionListeners = new();

    public TerminalApprovalService(ITerminalService terminalService)
    {
        _terminalService = terminalService;
    }

    public bool RequiresApproval(string commandLine, AppSettings settings)
    {
        var trimmed = (commandLine ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;

        // Read-only inspection commands never require interactive approval
        if (_terminalService.IsReadOnlyCommand(trimmed))
        {
            return false;
        }

        // User-configured explicit command allowlist prefixes. A prefix vouches for one command only:
        // "npm install; rm -rf x" must not ride through on an allowlisted "npm install".
        if (settings.CommandAllowlist is { Count: > 0 } &&
            ShellCommandSafety.IsSingleSimpleCommandForUserAllowlist(trimmed) &&
            settings.CommandAllowlist.Any(prefix =>
                !string.IsNullOrWhiteSpace(prefix) &&
                trimmed.StartsWith(prefix.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var policy = (settings.TerminalApprovalPolicy ?? "ask").Trim().ToLowerInvariant();
        if (policy == "auto_all" || (!settings.RequireApprovalForMutatingCommands && policy != "ask" && policy != "auto_build"))
        {
            return false;
        }

        if (policy == "auto_build" && _terminalService.IsSafeBuildOrCheckCommand(trimmed))
        {
            return false;
        }

        return true;
    }

    public IDisposable RegisterSessionListener(string sessionId, Action<PendingTerminalApprovalDto> onApprovalRequested)
    {
        _sessionListeners[sessionId] = onApprovalRequested;
        return new ListenerSubscription(_sessionListeners, sessionId);
    }

    public Task<TerminalApprovalDecision> RequestApprovalAsync(
        string? sessionId,
        string workingDirectory,
        string commandLine,
        string reason,
        CancellationToken ct = default) =>
        RequestApprovalAsync(sessionId, PendingTerminalApprovalDto.KindTerminal, commandLine, workingDirectory, reason, ct);

    public Task<TerminalApprovalDecision> RequestApprovalAsync(
        string? sessionId,
        string kind,
        string subject,
        string detail,
        string reason,
        CancellationToken ct = default) =>
        RequestAsync(sessionId, kind, subject, detail, reason, guard: null, ct);

    public Task<TerminalApprovalDecision> RequestGuardedApprovalAsync(
        string? sessionId,
        string kind,
        string subject,
        string detail,
        string reason,
        ApprovalGuardInfo guard,
        CancellationToken ct = default) =>
        RequestAsync(sessionId, kind, subject, detail, reason, guard, ct);

    private async Task<TerminalApprovalDecision> RequestAsync(
        string? sessionId,
        string kind,
        string subject,
        string detail,
        string reason,
        ApprovalGuardInfo? guard,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId) ||
            !_sessionListeners.TryGetValue(sessionId, out var listener))
        {
            // No live interactive UI stream attached (e.g. headless call) -> reject unapproved mutating command safely
            return TerminalApprovalDecision.Reject;
        }

        var approvalId = "term-appr-" + Guid.NewGuid().ToString("N")[..12];
        var tcs = new TaskCompletionSource<TerminalApprovalDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingApprovals[approvalId] = tcs;

        try
        {
            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            listener(new PendingTerminalApprovalDto(approvalId, subject, detail, reason, kind, guard));
            return await tcs.Task;
        }
        finally
        {
            _pendingApprovals.TryRemove(approvalId, out _);
        }
    }

    public bool ResolveApproval(string approvalId, TerminalApprovalDecision decision)
    {
        if (_pendingApprovals.TryGetValue(approvalId, out var tcs))
        {
            return tcs.TrySetResult(decision);
        }
        return false;
    }

    private sealed class ListenerSubscription : IDisposable
    {
        private readonly ConcurrentDictionary<string, Action<PendingTerminalApprovalDto>> _dict;
        private readonly string _key;

        public ListenerSubscription(ConcurrentDictionary<string, Action<PendingTerminalApprovalDto>> dict, string key)
        {
            _dict = dict;
            _key = key;
        }

        public void Dispose() => _dict.TryRemove(_key, out _);
    }
}
