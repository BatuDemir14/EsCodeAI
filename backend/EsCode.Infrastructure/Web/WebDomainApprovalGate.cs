using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// Asks the user before <c>web_fetch</c> contacts a host that is not approved yet, in every mode. The approval key
/// is the exact host (<see cref="WebApprovalHost"/>): never a parent domain, so subdomains and other tenants of a
/// shared suffix are asked about separately. The prompt shows the full URL, query string included, because whatever is in
/// it is sent to that site. Answers: once (this fetch only), this session (until the chat session is deleted or
/// the backend restarts) or always (stored in <see cref="AppSettings.WebFetchAllowedDomains"/>). Without a
/// connected chat stream nobody can answer and the fetch is refused. Every decision is audited (host only: the
/// URL may carry data that should not be copied into the log).
/// </summary>
public sealed class WebDomainApprovalGate : IWebDomainApprovals
{
    private const int MaxSessionEntries = 5_000;

    private readonly ITerminalApprovalService _approvals;
    private readonly ISettingsService _settings;
    private readonly IAuditRepository _audit;
    private readonly ConcurrentDictionary<(string Session, string Domain), bool> _sessionApprovals = new();

    public WebDomainApprovalGate(ITerminalApprovalService approvals, ISettingsService settings, IAuditRepository audit)
    {
        _approvals = approvals;
        _settings = settings;
        _audit = audit;
    }

    public void ForgetSession(string sessionId)
    {
        foreach (var key in _sessionApprovals.Keys.Where(k => k.Session == sessionId).ToList())
        {
            _sessionApprovals.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Null when <paramref name="uri"/> may be fetched; otherwise the refusal shown to the model.
    /// <paramref name="approvedInThisFetch"/> holds the hosts approved during the current call (a redirect back
    /// to one of them is not asked again).
    /// </summary>
    public async Task<string?> AuthorizeAsync(
        Uri uri,
        bool isRedirect,
        string? sessionId,
        string modeId,
        ISet<string> approvedInThisFetch,
        CancellationToken ct)
    {
        var host = WebApprovalHost.From(uri);
        if (approvedInThisFetch.Contains(host)) return null;

        var settings = await _settings.GetSettingsAsync(ct);
        if (settings.WebFetchAllowedDomains.Any(d => string.Equals(WebApprovalHost.Normalize(d), host, StringComparison.Ordinal)) ||
            (sessionId is not null && _sessionApprovals.ContainsKey((sessionId, host))))
        {
            approvedInThisFetch.Add(host);
            return null;
        }

        var reason = (isRedirect ? "Sayfa başka bir ana makineye yönlendiriyor. " : string.Empty) +
                     "Ajan bu adresi okumak için onayınızı bekliyor; adresteki her şey (sorgu dizesi dahil) bu siteye gönderilir. " +
                     $"Yalnızca bu ana makine: {host}";
        var decision = await _approvals.RequestApprovalAsync(sessionId, PendingTerminalApprovalDto.KindWeb, uri.AbsoluteUri, host, reason, ct);

        switch (decision)
        {
            case TerminalApprovalDecision.ApproveOnce:
                break;
            case TerminalApprovalDecision.ApproveForSession when sessionId is not null:
                if (_sessionApprovals.Count >= MaxSessionEntries) _sessionApprovals.Clear();
                _sessionApprovals[(sessionId, host)] = true;
                break;
            case TerminalApprovalDecision.ApproveAndAllowAlways:
                await AddAlwaysAsync(host, ct);
                break;
            default:
                await LogAsync(modeId, false, $"Rejected web_fetch to host '{host}'{(isRedirect ? " (redirect)" : string.Empty)}.", ct);
                return $"The user did not approve fetching from '{host}' (or no EsCode window was connected to ask). " +
                       "Respect this decision: do not retry this host or send its content elsewhere.";
        }

        approvedInThisFetch.Add(host);
        await LogAsync(modeId, true, $"Approved web_fetch to host '{host}' ({decision}){(isRedirect ? " (redirect)" : string.Empty)}.", ct);
        return null;
    }

    private async Task AddAlwaysAsync(string host, CancellationToken ct)
    {
        var latest = await _settings.GetSettingsAsync(ct);
        if (!latest.WebFetchAllowedDomains.Any(d => string.Equals(WebApprovalHost.Normalize(d), host, StringComparison.Ordinal)))
        {
            latest.WebFetchAllowedDomains.Add(host);
            await _settings.SaveSettingsAsync(latest, ct);
        }
    }

    private Task LogAsync(string modeId, bool allowed, string details, CancellationToken ct) =>
        _audit.LogAsync(new AuditLogEntry
        {
            Category = "WebFetch",
            Action = "DomainApproval",
            ModeId = modeId,
            Allowed = allowed,
            Details = details
        }, ct);
}
