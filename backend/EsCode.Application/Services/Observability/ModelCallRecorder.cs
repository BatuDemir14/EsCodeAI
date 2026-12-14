using System.Diagnostics;
using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Pricing;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Fills the <see cref="ModelCallTrace"/> of one running model call from the chunks the streamer already reads.
/// Never throws and never changes what the turn does.
/// </summary>
public sealed class ModelCallRecorder
{
    private readonly ModelCallTrace _call;
    private readonly LlmProviderConfig _provider;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    internal ModelCallRecorder(ModelCallTrace call, LlmProviderConfig provider)
    {
        _call = call;
        _provider = provider;
    }

    public ModelCallTrace Call => _call;

    public void Observe(LlmStreamChunk chunk)
    {
        if (_call.FirstByteMs is null &&
            (!string.IsNullOrEmpty(chunk.ContentDelta) || !string.IsNullOrEmpty(chunk.ReasoningDelta) || chunk.CompletedToolCall is not null))
        {
            _call.FirstByteMs = _clock.ElapsedMilliseconds;
        }
        if (chunk.Retry is { } retry)
        {
            _call.Retries.Add(new RetryTrace(retry.Attempt, retry.MaxAttempts, retry.DelaySeconds, retry.Kind.ToString()));
        }
        if (chunk.Notice is { } notice)
        {
            var name = notice switch
            {
                LlmStreamNotice.TextToolProtocolFallback => "text_tool_protocol",
                LlmStreamNotice.ThinkingUnsupported => "thinking_unsupported",
                _ => notice.ToString()
            };
            if (!_call.Fallbacks.Contains(name)) _call.Fallbacks.Add(name);
        }
    }

    /// <param name="reportedPromptTokens">Input tokens the provider reported; null when it reported none.</param>
    public void Complete(
        int promptTokens,
        int completionTokens,
        int cacheReadTokens,
        int cacheWriteTokens,
        int? reportedPromptTokens,
        int toolCallsRequested,
        AgentErrorInfo? error,
        bool cancelled)
    {
        _clock.Stop();
        _call.DurationMs = _clock.ElapsedMilliseconds;
        _call.PromptTokens = promptTokens;
        _call.CompletionTokens = completionTokens;
        _call.CacheReadTokens = cacheReadTokens;
        _call.CacheWriteTokens = cacheWriteTokens;
        _call.TokensEstimated = reportedPromptTokens is null;
        _call.ToolCallsRequested = toolCallsRequested;
        _call.EstimatedCostUsd = UsageCostCalculator.Calculate(
            UsageCostCalculator.ResolvePricing(_provider, _call.ModelId),
            promptTokens, completionTokens, cacheReadTokens, cacheWriteTokens);
        if (_call.Context is not null)
        {
            _call.Context = ContextBreakdownCalculator.ScaleTo(_call.Context, reportedPromptTokens);
        }

        if (cancelled)
        {
            _call.Outcome = "cancelled";
        }
        else if (error is not null)
        {
            _call.Outcome = "error";
            _call.ErrorKind = error.Kind;
            _call.ErrorMessage = TraceText.Cap(
                SecretRedactor.PatternsOnly.Redact(string.IsNullOrWhiteSpace(error.Detail) ? error.UserMessage : $"{error.UserMessage}\n{error.Detail}"),
                TraceText.ErrorChars);
        }
        else
        {
            _call.Outcome = toolCallsRequested > 0 ? "tool_calls" : "text";
        }
    }

    /// <summary>An attempt that stayed overloaded before sending anything and gave way to the provider's fallback model.</summary>
    public void CompleteSwitchedToFallback(string fallbackModel)
    {
        _clock.Stop();
        _call.DurationMs = _clock.ElapsedMilliseconds;
        _call.TokensEstimated = true;
        _call.Outcome = "error";
        _call.ErrorKind = "Overloaded";
        _call.Fallbacks.Add("fallback_model:" + fallbackModel);
    }

    /// <summary>For calls whose usage the agent does not count (tool-less closing calls).</summary>
    public void CompleteUnmeasured(bool cancelled, bool failed)
    {
        _clock.Stop();
        _call.DurationMs = _clock.ElapsedMilliseconds;
        _call.TokensEstimated = true;
        _call.Outcome = cancelled ? "cancelled" : (failed ? "error" : "text");
    }
}
