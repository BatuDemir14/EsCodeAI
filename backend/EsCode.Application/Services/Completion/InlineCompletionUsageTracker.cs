using EsCode.Application.Models;

namespace EsCode.Application.Services.Completion;

/// <summary>Counts inline completion calls, tokens and estimated cost since start-up, separately from chat.</summary>
public sealed class InlineCompletionUsageTracker
{
    private readonly object _gate = new();
    private int _requests;
    private int _failures;
    private long _promptTokens;
    private long _completionTokens;
    private decimal _cost;
    private int _unpriced;

    /// <param name="cost">Estimated cost of the call, or null when the model's price is unknown.</param>
    public void RecordCall(int promptTokens, int completionTokens, decimal? cost, bool failed)
    {
        lock (_gate)
        {
            _requests++;
            if (failed) _failures++;
            _promptTokens += Math.Max(0, promptTokens);
            _completionTokens += Math.Max(0, completionTokens);
            if (cost is { } known)
            {
                _cost += known;
            }
            else if (promptTokens > 0 || completionTokens > 0)
            {
                _unpriced++;
            }
        }
    }

    public InlineCompletionUsage Snapshot()
    {
        lock (_gate)
        {
            return new InlineCompletionUsage(_requests, _failures, _promptTokens, _completionTokens, _cost, _unpriced);
        }
    }
}
