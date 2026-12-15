using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Guards;
using EsCode.Application.Services.Permissions;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Guards;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Infrastructure.Tools;

public sealed class RunTerminalTool : IToolHandler
{
    private readonly ITerminalService _terminalService;
    private readonly IModePolicyService _modePolicyService;
    private readonly ITerminalApprovalService _approvalService;
    private readonly ISettingsService _settingsService;
    private readonly TerminalCommandGate _gate;
    private readonly TerminalPermissionPolicy _permissions;

    public RunTerminalTool(
        ITerminalService terminalService,
        IModePolicyService modePolicyService,
        ITerminalApprovalService approvalService,
        ISettingsService settingsService,
        TerminalCommandGate gate,
        TerminalPermissionPolicy permissions)
    {
        _permissions = permissions;
        _terminalService = terminalService;
        _modePolicyService = modePolicyService;
        _approvalService = approvalService;
        _settingsService = settingsService;
        _gate = gate;
    }

    public string Name => "run_terminal";
    public string Description => $"Execute a CLI command inside the active workspace directory (e.g., npm install, npm run build, dotnet build, dotnet test). Commands run in {PlatformShell.DisplayName}; use that shell's syntax. " +
        "Commands that delete, move or overwrite files always need the user's approval. Databases: prefer read-only queries (SELECT); " +
        "never DELETE/DROP/TRUNCATE/ALTER (refused) - for deletions use a soft delete such as UPDATE <table> SET isDeleted = 1 WHERE id = <id>; " +
        "always give UPDATE a WHERE clause. Never put passwords or tokens on the command line (they would be sent to the model provider); use environment variables or the client's config file.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.RunReadOnlyTerminal;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            command = new { type = "string", description = "Command line to run in workspace" },
            root = new { type = "string", description = "Optional name of the workspace root to run in (default: the first root)" }
        },
        required = new[] { "command" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var cmd = ListDirectoryTool.ExtractStringAny(argumentsJson, "command", "cmd", "script");
        if (string.IsNullOrWhiteSpace(cmd))
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'command' is required.");
        }

        var workingRoot = context.Workspace.Roots.FirstOrDefault();
        var rootName = ListDirectoryTool.ExtractStringAny(argumentsJson, "root", "rootName", "root_name")?.Trim().TrimEnd(':');
        if (!string.IsNullOrEmpty(rootName))
        {
            workingRoot = context.Workspace.FindRootByName(rootName);
            if (workingRoot is null)
            {
                return new ToolExecutionResult(
                    true,
                    false,
                    $"Parameter error: unknown workspace root '{rootName}'. Open roots: {string.Join(", ", context.Workspace.Roots.Select(r => r.Name))}.");
            }
        }
        var workingDirectory = workingRoot?.Path ?? string.Empty;

        if (_terminalService.IsDeniedCommand(cmd, context.Settings))
        {
            return new ToolExecutionResult(false, false, $"Security Policy Denied command: '{cmd}' matches CommandDenylist.");
        }

        var latestSettings = await _settingsService.GetSettingsAsync(ct);
        var gate = await _gate.AuthorizeAsync(context, cmd, workingDirectory, latestSettings, ct);
        if (gate.Refusal is not null)
        {
            return new ToolExecutionResult(false, false, gate.Refusal);
        }

        bool isReadOnly = _terminalService.IsReadOnlyCommand(cmd);
        if (!isReadOnly &&
            !_modePolicyService.IsPermissionGranted(context.ActiveMode, ToolPermissionFlags.RunMutatingTerminal, context.Settings))
        {
            return new ToolExecutionResult(
                false,
                false,
                $"Mode '{context.ActiveMode.Name}' only permits read-only terminal inspection; mutating command '{cmd}' was blocked.");
        }

        // Interactive User Approval Gate: the session's permission mode (issue #55) on top of TerminalApprovalPolicy and
        // the CommandAllowlist. A destructive command was already approved once by the gate above; that approval never
        // extends further.
        if (!gate.Approved && await _permissions.RequiresApprovalAsync(context, gate.Assessment, cmd, latestSettings, ct))
        {
            var info = gate.Assessment.Hits.Count > 0 ? new ApprovalGuardInfo(gate.Assessment.Hits, [], null, gate.Assessment.Warning) : null;
            var decision = info is null
                ? await _approvalService.RequestApprovalAsync(
                    context.SessionId,
                    workingDirectory,
                    cmd,
                    "Agent terminal komutu çalıştırmak için onayınızı bekliyor.",
                    ct)
                : await _approvalService.RequestGuardedApprovalAsync(
                    context.SessionId,
                    PendingTerminalApprovalDto.KindTerminal,
                    cmd,
                    workingDirectory,
                    "Agent terminal komutu çalıştırmak için onayınızı bekliyor.",
                    info,
                    ct);

            if (decision == TerminalApprovalDecision.Reject)
            {
                return new ToolExecutionResult(
                    false,
                    false,
                    $"User declined terminal command '{cmd}'. Respect the user's decision and do NOT retry the same command.");
            }

            if (decision == TerminalApprovalDecision.ApproveAndAllowAlways)
            {
                latestSettings.TerminalApprovalPolicy = "auto_all";
                latestSettings.RequireApprovalForMutatingCommands = false;
                await _settingsService.SaveSettingsAsync(latestSettings, ct);
            }
        }

        var res = await _terminalService.RunCommandAsync(
            workingDirectory,
            cmd,
            Math.Clamp(context.Settings.AgentTimeoutSeconds, 10, 180),
            ct);

        var output = $"ExitCode: {res.ExitCode} ({res.DurationMs}ms){(res.TimedOut ? " [TIMED OUT]" : "")}\nSTDOUT:\n{res.StdOut}\nSTDERR:\n{res.StdErr}".Trim();
        return new ToolExecutionResult(true, res.ExitCode == 0 && !res.TimedOut, output);
    }
}
