namespace EsCode.Benchmarks.Reporting;

/// <summary>Why a task did not pass. The values are part of the <c>results.json</c> schema.</summary>
public static class FailureCategories
{
    /// <summary>What scripted scenarios write in <c>expect</c> for a passed task.</summary>
    public const string Success = "success";

    public const string VerificationFailed = "verification_failed";
    public const string CapHit = "cap_hit";
    public const string LoopGuard = "loop_guard";
    public const string ModelError = "model_error";
    public const string ApprovalNeeded = "approval_needed";
    public const string Skipped = "skipped";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
        [VerificationFailed, CapHit, LoopGuard, ModelError, ApprovalNeeded, Skipped, Other];
}
