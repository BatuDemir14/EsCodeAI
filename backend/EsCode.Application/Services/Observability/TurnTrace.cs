using System.Diagnostics;
using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Collects the trace of one turn while it runs: the streamer adds model calls, the tool loop adds tool calls
/// and the orchestrator shows it every event. Everything is in memory and cheap; the record is built and written
/// in the background after the turn (<see cref="Interfaces.ITurnTraceSink"/>).
/// </summary>
public sealed class TurnTrace
{
    /// <summary>Most full request text kept per model call when the debugging setting is on.</summary>
    public const int MaxRequestTextChars = 1_000_000;

    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<ModelCallTrace> _modelCalls = [];
    private readonly List<ToolCallTrace> _toolCalls = [];
    private readonly List<TurnTraceEvent> _events = [];
    private readonly List<(int CallIndex, string Text)> _requestTexts = [];
    private object? _measuredTools;
    private (int Tokens, string Hash) _toolMeasure;

    public DateTime StartedAtUtc { get; } = DateTime.UtcNow;
    public long ElapsedMs => _clock.ElapsedMilliseconds;

    public string? AssistantMessageId { get; set; }
    public string? Outcome { get; private set; }
    public string? StopReason { get; private set; }
    public string? ErrorKind { get; private set; }
    public string? ErrorMessage { get; private set; }

    /// <summary>Set once the trace was handed to the sink, so it is written once.</summary>
    public bool Submitted { get; set; }

    /// <summary>Starts the record of a model call and measures what its request carries.</summary>
    public ModelCallRecorder BeginModelCall(string kind, AgentTurnState state, LlmCompletionRequest request, Func<string, int> estimate)
    {
        var call = new ModelCallTrace
        {
            Kind = kind,
            ProviderId = state.Provider.Id,
            ProviderKind = state.Provider.Kind.ToString(),
            ModelId = request.ModelId,
            StartOffsetMs = ElapsedMs
        };
        lock (_gate)
        {
            call.Index = _modelCalls.Count;
            _modelCalls.Add(call);
            if (!ReferenceEquals(_measuredTools, request.Tools))
            {
                _toolMeasure = ContextBreakdownCalculator.MeasureTools(request.Tools, estimate);
                _measuredTools = request.Tools;
            }
        }

        try
        {
            call.Context = ContextBreakdownCalculator.Calculate(
                request.Messages, state.InitialMessageCount, state.ProjectRules.PromptSection, _toolMeasure,
                state.AvailableInputBudget, estimate);
            if (state.Settings.TraceStoreFullRequests)
            {
                var text = JsonSerializer.Serialize(new
                {
                    model = request.ModelId,
                    messages = request.Messages.Select(m => new { m.Role, m.Content, m.Name, m.ToolCallId, toolCalls = m.ToolCalls }),
                    tools = request.Tools?.Select(t => t.Name)
                });
                lock (_gate) _requestTexts.Add((call.Index, TraceText.Cap(text, MaxRequestTextChars)));
                call.RequestTextStored = true;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or JsonException)
        {
            // A trace must never break a turn; the call is kept without its breakdown.
        }

        return new ModelCallRecorder(call, state.Provider);
    }

    public void RecordToolCall(LlmToolCall call, ToolExecutionRecord record, long startOffsetMs)
    {
        var trace = new ToolCallTrace
        {
            CallId = call.Id,
            Name = record.ToolName.Length > 0 ? record.ToolName : call.Name,
            StartOffsetMs = startOffsetMs,
            DurationMs = record.DurationMs,
            Outcome = ToolDecisionClassifier.Outcome(record),
            Decision = record.Allowed ? "allowed" : "denied",
            DecidedBy = ToolDecisionClassifier.DecidedBy(record),
            // Redacted by pattern before the cap and before anything is stored; exports redact again with the known values.
            ArgumentsPreview = SecretRedactor.ArgumentsTouchEnvFile(call.ArgumentsJson)
                ? SecretRedactor.EnvFileOmitted
                : SecretRedactor.PatternsOnly.RedactPreview(call.ArgumentsJson, TraceText.PreviewChars),
            ResultPreview = record.ContainsSecretsHint
                ? SecretRedactor.EnvFileOmitted
                : SecretRedactor.PatternsOnly.RedactPreview(record.ResultContent, TraceText.PreviewChars),
            Hooks = record.HookRuns?.ToList() ?? [],
            Permissions = record.PermissionDecisions?.ToList() ?? []
        };
        lock (_gate)
        {
            trace.ModelCallIndex = Math.Max(0, _modelCalls.Count - 1);
            _toolCalls.Add(trace);
        }
    }

    /// <summary>Notes the events of the stream that matter for the trace; everything else is ignored.</summary>
    public void Observe(AgentStreamEvent evt)
    {
        switch (evt.Type)
        {
            case "compaction_start":
                AddEvent("compaction_start", null);
                break;
            case "compaction":
                AddEvent("compaction", evt.Compaction is { } c
                    ? $"{c.CompactedMessageIds?.Count ?? 0} mesaj özetlendi"
                    : evt.Text);
                break;
            case "compaction_failed":
            case "notice":
            case "thinking_unsupported":
                AddEvent(evt.Type, evt.Text);
                break;
            case "checkpoint":
                AddEvent("checkpoint", evt.Checkpoint is { } cp ? $"{cp.FileCount} dosya" : null);
                break;
            case "hook" when evt.Hook is { ToolName: null } hook:
                AddEvent("hook", $"{hook.Event} · {hook.Name}: {hook.Outcome} ({hook.DurationMs} ms)");
                break;
            case "terminal_approval" when evt.Approval is { } approval:
                AddEvent("approval_requested", $"{approval.Kind}: {approval.Command}");
                break;
            case "error":
                Outcome = "error";
                ErrorKind = evt.Error?.Kind;
                ErrorMessage = TraceText.Cap(SecretRedactor.PatternsOnly.Redact(evt.Error?.UserMessage ?? evt.Text), TraceText.ErrorChars);
                AddEvent("error", ErrorMessage);
                break;
            case "usage":
                AssistantMessageId = evt.MessageId ?? AssistantMessageId;
                break;
            case "done":
                Outcome = "completed";
                StopReason = evt.StopReason;
                AssistantMessageId = evt.MessageId ?? AssistantMessageId;
                if (evt.StopReason is not null) AddEvent("stop", evt.StopReason);
                break;
        }
    }

    /// <summary>The record to store; a snapshot, safe to hand to another thread.</summary>
    public TurnTraceRecord ToRecord(AgentTurnState state)
    {
        lock (_gate)
        {
            return new TurnTraceRecord
            {
                SessionId = state.Session.Id,
                UserMessageId = state.UserMessage.Id,
                AssistantMessageId = AssistantMessageId,
                StartedAtUtc = StartedAtUtc,
                DurationMs = ElapsedMs,
                ModeId = state.Mode.Id,
                PermissionMode = state.PermissionMode,
                ProviderId = state.Provider.Id,
                ProviderKind = state.Provider.Kind.ToString(),
                ModelId = state.ModelId,
                Outcome = ResolveOutcome(state),
                StopReason = StopReason ?? state.StopReason,
                ErrorKind = ErrorKind,
                ErrorMessage = ErrorMessage,
                PromptTokens = state.TotalPromptTokens,
                CompletionTokens = state.TotalCompletionTokens,
                CacheReadTokens = state.TotalCacheReadTokens,
                CacheWriteTokens = state.TotalCacheCreationTokens,
                EstimatedCostUsd = state.EstimatedCostUsd,
                ContextLimitTokens = state.AvailableInputBudget,
                ModelCalls = [.. _modelCalls],
                ToolCalls = [.. _toolCalls],
                Events = [.. _events],
                RequestTextStored = _requestTexts.Count > 0
            };
        }
    }

    public IReadOnlyList<TraceRequestText> RequestTexts(string traceId)
    {
        lock (_gate) return _requestTexts.Select(r => new TraceRequestText(traceId, r.CallIndex, r.Text)).ToList();
    }

    private string ResolveOutcome(AgentTurnState state)
    {
        if (state.PromptBlockedByHook is not null) return "blocked";
        if (Outcome is not null) return Outcome;
        return state.WasCancelled || state.LinkedCt.IsCancellationRequested ? "cancelled" : "interrupted";
    }

    private void AddEvent(string type, string? text)
    {
        var kept = string.IsNullOrEmpty(text) ? null : TraceText.Cap(SecretRedactor.PatternsOnly.Redact(text), TraceText.EventChars);
        lock (_gate) _events.Add(new TurnTraceEvent(ElapsedMs, type, kept));
    }
}
