namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Retry schedule for transient provider failures (rate limit, overload, network): at most
/// <see cref="MaxAttempts"/> sends, exponential backoff of 1s, 2s, 4s, 8s... capped at <see cref="MaxDelay"/>.
/// A delay requested by the provider is honoured when it is longer than the backoff step (still capped).
/// </summary>
public sealed class LlmRetryPolicy
{
    public const int DefaultMaxAttempts = 4;
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    private readonly Func<TimeSpan, CancellationToken, Task> _wait;

    /// <param name="wait">How to wait between attempts; tests pass a recorder instead of a real delay.</param>
    public LlmRetryPolicy(Func<TimeSpan, CancellationToken, Task>? wait = null, int maxAttempts = DefaultMaxAttempts)
    {
        _wait = wait ?? Task.Delay;
        MaxAttempts = Math.Max(1, maxAttempts);
    }

    public int MaxAttempts { get; }

    /// <param name="failedAttempt">1-based number of the attempt that just failed.</param>
    /// <param name="retryAfter">Delay the provider asked for, if any.</param>
    public static TimeSpan DelayFor(int failedAttempt, TimeSpan? retryAfter)
    {
        var exponent = Math.Clamp(failedAttempt - 1, 0, 10);
        var delay = TimeSpan.FromSeconds(Math.Pow(2, exponent));
        if (retryAfter is { } requested && requested > delay)
        {
            delay = requested;
        }
        return delay > MaxDelay ? MaxDelay : delay;
    }

    public Task WaitAsync(TimeSpan delay, CancellationToken ct) => _wait(delay, ct);
}
