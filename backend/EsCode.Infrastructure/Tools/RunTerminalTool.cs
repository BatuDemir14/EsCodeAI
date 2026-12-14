using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Terminal;

namespace EsCode.Infrastructure.Tools;

public sealed class RunTerminalTool : IToolHandler
{
    private readonly ITerminalService _terminalService;
    private readonly IModePolicyService _modePolicyService;
    private readonly ITerminalApprovalService _approvalService;
    private readonly ISettingsService _settingsService;

    public RunTerminalTool(
        ITerminalService terminalService,
        IModePolicyService modePolicyService,
        ITerminalApprovalService approvalService,
        ISettingsService settingsService)
    {
        _terminalService = terminalService;
        _modePolicyService = modePolicyService;
        _approvalService = approvalService;
        _settingsService = settingsService;
    }

    public string Name => "run_terminal";
    public string Description => $"Execute a CLI command inside the active workspace directory (e.g., npm install, npm run build, dotnet build, dotnet test). Commands run in {PlatformShell.DisplayName}; use that shell's syntax.";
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

        bool isReadOnly = _terminalService.IsReadOnlyCommand(cmd);
        if (!isReadOnly &&
            !_modePolicyService.IsPermissionGranted(context.ActiveMode, ToolPermissionFlags.RunMutatingTerminal, context.Settings))
        {
            return new ToolExecutionResult(
                false,
                false,
                $"Mode '{context.ActiveMode.Name}' only permits read-only terminal inspection; mutating command '{cmd}' was blocked.");
        }

        // Interactive User Approval Gate (respects TerminalApprovalPolicy & CommandAllowlist in Settings!)
        var latestSettings = await _settingsService.GetSettingsAsync(ct);
        if (_approvalService.RequiresApproval(cmd, latestSettings))
        {
            var decision = await _approvalService.RequestApprovalAsync(
                context.SessionId,
                workingDirectory,
                cmd,
                "Agent terminal komutu çalıştırmak için onayınızı bekliyor.",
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
