using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Whether a language server may be started. Starting one runs project-controlled code (the workspace's
/// TypeScript and tsserver plugins; MSBuild evaluation of the project for C#), so it is treated exactly like the
/// equivalent check command in the terminal:
/// <list type="bullet">
/// <item>The user's explicit start for this root and language (remembered until the app exits) always allows it.</item>
/// <item>The editor (the user opened or saved a file) may start it when the terminal approval policy would run the
/// equivalent command without asking ("auto_build", "auto_all", the user's allowlist).</item>
/// <item>The agent may start it only when, in addition, the active mode grants the terminal permission that command
/// needs (<see cref="RequiredAgentPermissions"/>, the same check the terminal tool makes, which also honours the
/// "agent terminal" switch). Plan, Ask and read-only custom modes therefore never start a server.</item>
/// </list>
/// Nobody is prompted from here: with the "ask" policy a server starts only by the user's explicit start.
/// </summary>
internal sealed class LanguageServerLaunchPolicy
{
    /// <summary>The equivalent commands (tsc, dotnet build) are not read-only, so the terminal tool needs both flags.</summary>
    public const ToolPermissionFlags RequiredAgentPermissions = ToolPermissionFlags.RunReadOnlyTerminal | ToolPermissionFlags.RunMutatingTerminal;

    private readonly ISettingsService _settings;
    private readonly ITerminalApprovalService _approvals;
    private readonly IModePolicyService _modes;
    private readonly ConcurrentDictionary<string, bool> _approvedByUser = new(StringComparer.Ordinal);

    public LanguageServerLaunchPolicy(ISettingsService settings, ITerminalApprovalService approvals, IModePolicyService modes)
    {
        _settings = settings;
        _approvals = approvals;
        _modes = modes;
    }

    public void ApproveByUser(string key) => _approvedByUser[key] = true;

    /// <summary>Null when the start is allowed; otherwise why not (for the tool result and the status).</summary>
    public async Task<string?> WhyNotAsync(
        string key, LanguageServerDefinition definition, DiagnosticsTrigger trigger, ToolExecutionContext? agentContext, CancellationToken ct)
    {
        if (_approvedByUser.ContainsKey(key)) return null;
        var settings = await _settings.GetSettingsAsync(ct);
        if (trigger == DiagnosticsTrigger.Agent &&
            (agentContext is null || !_modes.IsPermissionGranted(agentContext.ActiveMode, RequiredAgentPermissions, settings)))
        {
            return LanguageServerSkipReasons.ModeMayNotStart;
        }
        return _approvals.RequiresApproval(definition.EquivalentCheckCommand, settings) ? LanguageServerSkipReasons.ApprovalRequired : null;
    }
}
