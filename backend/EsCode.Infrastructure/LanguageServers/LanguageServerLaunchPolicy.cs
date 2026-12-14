using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Whether a language server may be started without asking. Starting one runs project-controlled code (the
/// workspace's TypeScript and tsserver plugins; MSBuild evaluation of the project for C#), so it is treated like
/// the equivalent check command in the terminal: allowed when the terminal approval policy would run that command
/// without asking (e.g. "auto_build", "auto_all" or the user's allowlist), or after the user started this server
/// for this root explicitly (remembered until the app exits). Nobody is ever prompted from here, so a read-only
/// mode or an agent turn can never cause a start the policy would ask about. An agent-triggered start also needs
/// the agent terminal to be enabled.
/// </summary>
internal sealed class LanguageServerLaunchPolicy
{
    private readonly ISettingsService _settings;
    private readonly ITerminalApprovalService _approvals;
    private readonly ConcurrentDictionary<string, bool> _approvedByUser = new(StringComparer.Ordinal);

    public LanguageServerLaunchPolicy(ISettingsService settings, ITerminalApprovalService approvals)
    {
        _settings = settings;
        _approvals = approvals;
    }

    public void ApproveByUser(string key) => _approvedByUser[key] = true;

    public async Task<bool> MayStartAsync(string key, LanguageServerDefinition definition, DiagnosticsTrigger? trigger, CancellationToken ct)
    {
        if (_approvedByUser.ContainsKey(key)) return true;
        var settings = await _settings.GetSettingsAsync(ct);
        if (trigger == DiagnosticsTrigger.Agent && !settings.AllowAgentTerminal) return false;
        return !_approvals.RequiresApproval(definition.EquivalentCheckCommand, settings);
    }
}
