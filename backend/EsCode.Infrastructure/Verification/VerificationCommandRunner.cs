using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Verification;

/// <summary>Runs a build/test command for verification, honouring the terminal approval policy.</summary>
internal sealed class VerificationCommandRunner
{
    private readonly ITerminalService _terminalService;
    private readonly ITerminalApprovalService _approvalService;
    private readonly ISettingsService _settingsService;

    public VerificationCommandRunner(
        ITerminalService terminalService,
        ITerminalApprovalService approvalService,
        ISettingsService settingsService)
    {
        _terminalService = terminalService;
        _approvalService = approvalService;
        _settingsService = settingsService;
    }

    public async Task<TerminalCommandResult?> RunApprovedVerificationCommandAsync(
        string workingDir,
        string command,
        int timeoutSeconds,
        string? sessionId,
        List<string> deferredNotes,
        CancellationToken ct)
    {
        // Issue #52: a verification command never deletes or overwrites anything without the user; skip it instead.
        var assessment = Guards.TerminalCommandGate.Assess(command, workingDir);
        if (assessment.Level is Application.Services.Guards.CommandSafety.Destructive or Application.Services.Guards.CommandSafety.Forbidden)
        {
            deferredNotes.Add($"skipped '{command}' (guarded command)");
            return null;
        }

        var liveSettings = await _settingsService.GetSettingsAsync(ct);
        if (Application.Services.Guards.CommandGuard.RequiresApproval(assessment, command, liveSettings))
        {
            var decision = await _approvalService.RequestApprovalAsync(
                sessionId,
                workingDir,
                command,
                "Otomatik kod doğrulama (kurulum / build / test) için terminal izni bekleniyor.",
                ct);

            if (decision == TerminalApprovalDecision.Reject)
            {
                deferredNotes.Add($"skipped '{command}' (terminal approval not granted)");
                return null;
            }

            if (decision == TerminalApprovalDecision.ApproveAndAllowAlways)
            {
                liveSettings.TerminalApprovalPolicy = "auto_all";
                liveSettings.RequireApprovalForMutatingCommands = false;
                await _settingsService.SaveSettingsAsync(liveSettings, ct);
            }
        }

        return await _terminalService.RunCommandAsync(workingDir, command, timeoutSeconds, ct);
    }
}
