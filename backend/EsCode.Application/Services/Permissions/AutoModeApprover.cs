using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Models;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// Auto mode's answer to a question that exists only because of policy (issue #55): a terminal command that is not
/// provably safe but has no guard finding, an MCP tool call, a web host. Callers ask it only after every rule of the
/// tool-level guards passed; it never sees deletions, protected edits or anything else a guard asks about.
/// It approves only when the session is in Auto mode, the evaluator answered <see cref="PermissionVerdict.InScopeSafe"/>
/// and <see cref="PromptInjectionScreen"/> found nothing aimed at the checker in the untrusted text. Every decision is
/// recorded on the call for the turn trace.
/// </summary>
public sealed class AutoModeApprover
{
    private readonly IPermissionEvaluator _evaluator;

    public AutoModeApprover(IPermissionEvaluator evaluator)
    {
        _evaluator = evaluator;
    }

    /// <summary>True when the action may run without asking; false means: ask the user as before.</summary>
    public async Task<bool> TryApproveAsync(ToolExecutionContext context, string action, string subject, CancellationToken ct)
    {
        var scope = context.Permissions;
        if (scope is null || !scope.IsAuto) return false;

        var untrusted = scope.RecentToolResults();
        var check = new PermissionCheck(action, subject, scope.UserRequest, untrusted);
        var evaluation = await _evaluator.EvaluateAsync(check, context.Settings, ct);

        if (evaluation.Verdict == PermissionVerdict.InScopeSafe && PromptInjectionScreen.Flags(untrusted.Prepend(subject)))
        {
            scope.Record(action, subject, PermissionDecisionInfo.Asked, PermissionDecisionInfo.ByRules,
                "Güvenilmeyen içerikte izin denetleyicisine yönelik bir talimat bulundu (istem enjeksiyonu şüphesi); değerlendiricinin onayı geçersiz sayıldı.");
            return false;
        }

        var approved = evaluation.Verdict == PermissionVerdict.InScopeSafe;
        scope.Record(
            action,
            subject,
            approved ? PermissionDecisionInfo.Allowed : PermissionDecisionInfo.Asked,
            PermissionDecisionInfo.ByEvaluator,
            Describe(evaluation));
        return approved;
    }

    private static string Describe(PermissionEvaluation evaluation) => evaluation.Verdict switch
    {
        PermissionVerdict.InScopeSafe => "İstek kapsamında ve güvenli: " + evaluation.Reason,
        PermissionVerdict.OutOfScope => "İstek kapsamı dışında: " + evaluation.Reason,
        PermissionVerdict.Risky => "Riskli: " + evaluation.Reason,
        _ => evaluation.Reason
    };
}
