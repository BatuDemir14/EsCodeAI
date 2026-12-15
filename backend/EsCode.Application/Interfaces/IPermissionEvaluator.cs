using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Judges whether an action may run without asking in Auto mode (issue #55). Fails closed: any problem (no evaluator
/// configured, provider error, timeout, an answer outside the schema) is <see cref="PermissionVerdict.Unavailable"/>,
/// which asks. Throws only when <paramref name="ct"/> itself is cancelled.
/// </summary>
public interface IPermissionEvaluator
{
    Task<PermissionEvaluation> EvaluateAsync(PermissionCheck check, AppSettings settings, CancellationToken ct = default);
}
