using System.Diagnostics;

namespace EsCode.Infrastructure.Web;

/// <summary>
/// The time limit of one fetch, counting only network time: it is paused while the user is asked to approve a
/// hop and resumed with what is left of the limit.
/// </summary>
internal sealed class NetworkClock
{
    private readonly CancellationTokenSource _timeout;
    private readonly TimeSpan _limit;
    private readonly Stopwatch _elapsed = new();

    public NetworkClock(CancellationTokenSource timeout, TimeSpan limit)
    {
        _timeout = timeout;
        _limit = limit;
    }

    public void Pause()
    {
        _elapsed.Stop();
        _timeout.CancelAfter(Timeout.InfiniteTimeSpan);
    }

    /// <summary>Restarts the limit with the remaining time and returns the token network calls use.</summary>
    public CancellationToken Resume()
    {
        var remaining = _limit - _elapsed.Elapsed;
        _timeout.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        _elapsed.Start();
        return _timeout.Token;
    }
}
