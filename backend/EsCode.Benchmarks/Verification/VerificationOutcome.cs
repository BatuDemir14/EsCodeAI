namespace EsCode.Benchmarks.Verification;

/// <summary>Result of the hidden verification of one task.</summary>
/// <param name="OutputTail">Last lines of the verifier's output, for the report notes.</param>
public sealed record VerificationOutcome(bool Passed, bool TimedOut, int ExitCode, long DurationMs, string OutputTail);
