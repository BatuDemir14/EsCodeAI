using EsCode.Application.Models;
using EsCode.Application.Services.Guards;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// Whether the normal terminal approval is asked for a command the guards let through (issue #55). Destructive and
/// forbidden commands never get here: <c>TerminalCommandGate</c> already asked about or refused them, in every mode.
/// <list type="bullet">
/// <item>"ask" and "accept_edits" (and no permission scope): exactly the rule of issue #52
/// (<see cref="CommandGuard.RequiresApproval"/>: terminal approval policy and the user's allowlist).</item>
/// <item>"auto": provably safe commands run; then <see cref="AutoCommandRules"/> asks about anything a guard reported,
/// paths outside the workspace, secret files and code the agent wrote this turn; exact build/test entry points and
/// allowlisted prefixes run; everything else runs only when the evaluator judged it in scope and safe.</item>
/// </list>
/// </summary>
public sealed class TerminalPermissionPolicy
{
    public const string Action = "terminal";

    private readonly AutoModeApprover _approver;
    private readonly TurnWrittenFiles? _written;

    public TerminalPermissionPolicy(AutoModeApprover approver, TurnWrittenFiles? written = null)
    {
        _approver = approver;
        _written = written;
    }

    public async Task<bool> RequiresApprovalAsync(
        ToolExecutionContext context,
        CommandAssessment assessment,
        string command,
        AppSettings settings,
        CancellationToken ct)
    {
        var scope = context.Permissions;
        if (scope is null || !scope.IsAuto) return CommandGuard.RequiresApproval(assessment, command, settings);
        if (assessment.Level == CommandSafety.Safe) return false;

        var roots = context.Workspace.Roots.Select(r => r.Path).ToList();
        if (AutoCommandRules.AskReason(assessment, command, roots, scope.WrittenFiles(), _written?.For(context.TurnId)) is { } reason)
        {
            scope.Record(Action, command, PermissionDecisionInfo.Asked, PermissionDecisionInfo.ByRules, reason);
            return true;
        }

        switch (assessment.Level)
        {
            case CommandSafety.EntryPoint:
                scope.Record(Action, command, PermissionDecisionInfo.Allowed, PermissionDecisionInfo.ByRules,
                    "Bilinen bir derleme/test komutu (tam biçimiyle).");
                return false;
            case CommandSafety.NeedsApproval when !CommandGuard.RequiresApproval(assessment, command, settings):
                scope.Record(Action, command, PermissionDecisionInfo.Allowed, PermissionDecisionInfo.ByAllowlist,
                    "Kullanıcının izin listesindeki bir komut ön eki.");
                return false;
            case CommandSafety.NeedsApproval:
                return !await _approver.TryApproveAsync(context, Action, command, ct);
            default:
                scope.Record(Action, command, PermissionDecisionInfo.Asked, PermissionDecisionInfo.ByRules,
                    "Koruma kuralları bu komutu her kipte sorar.");
                return true;
        }
    }
}
