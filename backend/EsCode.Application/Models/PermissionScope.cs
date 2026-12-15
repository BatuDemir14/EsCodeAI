using EsCode.Application.Services.Observability;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <summary>
/// What the permission layer (issue #55) knows about the turn a tool call belongs to: the session's permission mode,
/// the user's request (the only trusted statement of intent), recent tool output (untrusted), the files the agent
/// wrote this turn, and the decisions made for the current call. The tool broker gives every call its own copy
/// (<see cref="ForCall"/>) so decisions land on the right call in the trace. A context without a scope behaves as
/// <see cref="PermissionModes.Ask"/>.
/// </summary>
public sealed class PermissionScope
{
    private const int MaxSubjectChars = 300;
    private const int MaxReasonChars = 300;

    private readonly Func<IReadOnlyList<string>> _recentToolResults;
    private readonly Func<IReadOnlyList<string>> _writtenFiles;
    private readonly List<PermissionDecisionInfo> _decisions = [];

    public PermissionScope(
        string mode,
        string userRequest,
        bool autoAcceptEdits = false,
        Func<IReadOnlyList<string>>? recentToolResults = null,
        Func<IReadOnlyList<string>>? writtenFiles = null)
    {
        Mode = PermissionModes.Normalize(mode);
        UserRequest = userRequest ?? string.Empty;
        AutoAcceptEdits = autoAcceptEdits && Mode != PermissionModes.Ask;
        _recentToolResults = recentToolResults ?? (() => []);
        _writtenFiles = writtenFiles ?? (() => []);
    }

    public string Mode { get; }

    public string UserRequest { get; }

    /// <summary>True in Accept-edits and Auto mode outside background jobs: agent edits are kept without review.</summary>
    public bool AutoAcceptEdits { get; }

    public bool IsAuto => Mode == PermissionModes.Auto;

    /// <summary>The last tool results of the turn (untrusted data for the evaluator); empty when unavailable.</summary>
    public IReadOnlyList<string> RecentToolResults() => Safe(_recentToolResults);

    /// <summary>Relative paths (as the diffs name them) of the files the agent created or changed this turn.</summary>
    public IReadOnlyList<string> WrittenFiles() => Safe(_writtenFiles);

    public IReadOnlyList<PermissionDecisionInfo> Decisions
    {
        get
        {
            lock (_decisions) return [.. _decisions];
        }
    }

    /// <summary>A copy for one tool call: same turn data, an empty decision list.</summary>
    public PermissionScope ForCall() => new(Mode, UserRequest, AutoAcceptEdits, _recentToolResults, _writtenFiles);

    /// <summary>Records a decision; the subject is redacted by pattern and capped, the reason capped to one line.</summary>
    public void Record(string action, string subject, string verdict, string decidedBy, string reason)
    {
        var info = new PermissionDecisionInfo(
            Mode,
            action,
            SecretRedactor.PatternsOnly.RedactPreview(subject, MaxSubjectChars),
            verdict,
            decidedBy,
            OneLine(reason, MaxReasonChars));
        lock (_decisions) _decisions.Add(info);
    }

    private static string OneLine(string? text, int max)
    {
        var flat = string.Join(' ', (text ?? string.Empty).Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    private static IReadOnlyList<string> Safe(Func<IReadOnlyList<string>> source)
    {
        try
        {
            return source();
        }
        catch (InvalidOperationException)
        {
            // The turn's lists changed while being read: no extra data is the safe answer.
            return [];
        }
    }
}
