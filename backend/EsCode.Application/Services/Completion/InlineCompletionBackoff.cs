namespace EsCode.Application.Services.Completion;

/// <summary>
/// After a failed or timed-out completion call, further calls are refused for a while instead of hammering the
/// provider: 2 s after the first failure, doubling per consecutive failure up to 60 s, or longer when the
/// provider asked for it (Retry-After, still capped). A successful call resets it.
/// </summary>
public sealed class InlineCompletionBackoff
{
    public static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private int _consecutiveFailures;
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;

    public InlineCompletionBackoff(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool IsBackingOff
    {
        get
        {
            lock (_gate)
            {
                return _time.GetUtcNow() < _blockedUntil;
            }
        }
    }

    public int ConsecutiveFailures
    {
        get
        {
            lock (_gate)
            {
                return _consecutiveFailures;
            }
        }
    }

    /// <returns>How long calls are refused from now.</returns>
    public TimeSpan RecordFailure(TimeSpan? retryAfter = null)
    {
        lock (_gate)
        {
            _consecutiveFailures++;
            var exponent = Math.Min(_consecutiveFailures - 1, 10);
            var delay = TimeSpan.FromTicks(InitialDelay.Ticks * (1L << exponent));
            if (retryAfter is { } requested && requested > delay) delay = requested;
            if (delay > MaxDelay) delay = MaxDelay;
            _blockedUntil = _time.GetUtcNow() + delay;
            return delay;
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
            _blockedUntil = DateTimeOffset.MinValue;
        }
    }
}
