using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// What the runner learns from the agent's stream events. It reads them generically (event type, job status,
/// bracketed result marker, error) and never reaches into the agent's internal state, so a stop reason this
/// runner does not know ends up as <see cref="StopReasons.Other"/> instead of breaking the run.
/// </summary>
public sealed class AgentTurnSummary
{
    private static readonly HashSet<string> KnownEventTypes = new(StringComparer.Ordinal)
    {
        "session", "reasoning", "delta", "tool_start", "tool_result", "diff_created", "terminal_approval",
        "subagent", "usage", "retrying", "notice", "thinking_unsupported", "compaction_start", "compaction",
        "compaction_failed", "error", "done"
    };

    private readonly SortedSet<string> _unknownEventTypes = new(StringComparer.Ordinal);
    private AgentTaskStatus? _lastJobStatus;
    private string _lastJobSummary = string.Empty;
    private bool _sawDone;
    private bool _cancelled;
    private string? _unknownStopHint;

    public int FailedToolCalls { get; private set; }

    /// <summary>The model error of the turn (kind and provider detail), when there was one.</summary>
    public AgentErrorInfo? Error { get; private set; }

    /// <summary>An exception the agent loop threw instead of ending the stream.</summary>
    public string? RunnerError { get; private set; }

    public IReadOnlyCollection<string> UnknownEventTypes => _unknownEventTypes;

    public void BeginTurn()
    {
        _lastJobStatus = null;
        _lastJobSummary = string.Empty;
        _sawDone = false;
        _cancelled = false;
        _unknownStopHint = null;
        Error = null;
        RunnerError = null;
    }

    public void Observe(AgentStreamEvent evt)
    {
        switch (evt.Type)
        {
            case "tool_result" when evt.Tool is { Success: false }:
                FailedToolCalls++;
                break;
            case "subagent" when evt.SubAgent is { ParentJobId: null } job:
                _lastJobStatus = job.Status;
                _lastJobSummary = job.ResultSummary ?? string.Empty;
                break;
            case "error":
                Error = evt.Error ?? new AgentErrorInfo("Unknown", evt.Text ?? string.Empty, evt.Text ?? string.Empty);
                break;
            case "done":
                _sawDone = true;
                break;
            default:
                if (!KnownEventTypes.Contains(evt.Type))
                {
                    _unknownEventTypes.Add(evt.Type);
                    if (LooksLikeStop(evt.Type))
                    {
                        _unknownStopHint = evt.Type + " " + evt.Text;
                    }
                }
                break;
        }
    }

    public void MarkCancelled() => _cancelled = true;

    public void MarkRunnerError(string message) => RunnerError = message;

    /// <summary>One of <see cref="StopReasons"/>.</summary>
    public string StopReason
    {
        get
        {
            if (Error is not null) return StopReasons.ModelError;
            if (RunnerError is not null) return StopReasons.Other;
            if (_unknownStopHint is not null)
            {
                return MentionsLoop(_unknownStopHint) ? StopReasons.LoopGuard : StopReasons.Other;
            }

            return _lastJobStatus switch
            {
                AgentTaskStatus.Completed or AgentTaskStatus.WaitingForApproval => StopReasons.Completed,
                AgentTaskStatus.Paused => PausedReason(_lastJobSummary),
                AgentTaskStatus.Failed => StopReasons.ModelError,
                AgentTaskStatus.Cancelled => StopReasons.Cancelled,
                _ when _cancelled => StopReasons.Cancelled,
                _ when _sawDone => StopReasons.Completed,
                _ => StopReasons.Other
            };
        }
    }

    /// <summary>A paused job says why in a bracketed marker at the start of its summary.</summary>
    private static string PausedReason(string summary)
    {
        var marker = summary.StartsWith('[') && summary.Contains(']')
            ? summary[..summary.IndexOf(']')]
            : string.Empty;
        if (MentionsLoop(marker)) return StopReasons.LoopGuard;
        if (marker.Contains("budget", StringComparison.OrdinalIgnoreCase) ||
            marker.Contains("limit", StringComparison.OrdinalIgnoreCase) ||
            marker.Contains("cap", StringComparison.OrdinalIgnoreCase))
        {
            return StopReasons.AgentBudget;
        }
        return StopReasons.Other;
    }

    private static bool MentionsLoop(string text) => text.Contains("loop", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeStop(string eventType) =>
        eventType.Contains("stop", StringComparison.OrdinalIgnoreCase) ||
        eventType.Contains("loop", StringComparison.OrdinalIgnoreCase) ||
        eventType.Contains("limit", StringComparison.OrdinalIgnoreCase) ||
        eventType.Contains("guard", StringComparison.OrdinalIgnoreCase);
}
