namespace EsCode.Application.Models;

/// <summary>What the permission evaluator decided and why (a short sentence, shown in the turn trace).</summary>
public sealed record PermissionEvaluation(PermissionVerdict Verdict, string Reason)
{
    public static PermissionEvaluation Unavailable(string reason) => new(PermissionVerdict.Unavailable, reason);
}
