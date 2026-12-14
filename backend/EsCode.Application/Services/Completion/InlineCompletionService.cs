using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Pricing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Application.Services.Completion;

/// <summary>
/// Ghost-text completion: checks the switch and the file, builds a prefix/suffix prompt, calls the completion
/// model with a 256-token cap and a time-out, and cleans the answer. Failures are logged (never their text or
/// the file content) and answered with an empty suggestion; repeated failures back off.
/// </summary>
public sealed class InlineCompletionService : IInlineCompletionService
{
    private const double Temperature = 0.1;

    private readonly ISettingsService _settingsService;
    private readonly IProviderModelResolver _providerModelResolver;
    private readonly ILlmClientFactory _llmClientFactory;
    private readonly InlineCompletionBackoff _backoff;
    private readonly InlineCompletionUsageTracker _usage;
    private readonly InlineCompletionOptions _options;
    private readonly ILogger<InlineCompletionService> _logger;

    public InlineCompletionService(
        ISettingsService settingsService,
        IProviderModelResolver providerModelResolver,
        ILlmClientFactory llmClientFactory,
        InlineCompletionBackoff backoff,
        InlineCompletionUsageTracker usage,
        InlineCompletionOptions options,
        ILogger<InlineCompletionService>? logger = null)
    {
        _settingsService = settingsService;
        _providerModelResolver = providerModelResolver;
        _llmClientFactory = llmClientFactory;
        _backoff = backoff;
        _usage = usage;
        _options = options;
        _logger = logger ?? NullLogger<InlineCompletionService>.Instance;
    }

    public InlineCompletionUsage GetUsage() => _usage.Snapshot();

    public async Task<InlineCompletionResponse> CompleteAsync(InlineCompletionRequest request, CancellationToken ct = default)
    {
        var settings = await _settingsService.GetSettingsAsync(ct);
        if (!settings.InlineCompletionEnabled)
        {
            return InlineCompletionResponse.Empty(InlineCompletionStatus.Disabled);
        }

        if (InlineCompletionPathPolicy.IsBlocked(request.FilePath, settings.IgnoredDirectories) ||
            InlineCompletionPathPolicy.LooksBinary(request.Prefix) ||
            InlineCompletionPathPolicy.LooksBinary(request.Suffix))
        {
            _logger.LogDebug("Inline completion skipped: the file is protected, ignored or binary.");
            return InlineCompletionResponse.Empty(InlineCompletionStatus.Skipped);
        }

        if (_backoff.IsBackingOff)
        {
            return InlineCompletionResponse.Empty(InlineCompletionStatus.BackingOff);
        }

        var prefix = InlineCompletionPromptBuilder.TrimPrefix(request.Prefix);
        var suffix = InlineCompletionPromptBuilder.TrimSuffix(request.Suffix);
        var snippets = InlineCompletionPromptBuilder.SelectSnippets(request.FilePath, request.OpenTabSnippets, settings.IgnoredDirectories);
        var messages = InlineCompletionPromptBuilder.Build(request.FilePath, request.Language, prefix, suffix, snippets);

        bool hasOwnModel = !string.IsNullOrWhiteSpace(settings.InlineCompletionModelId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);

        var answer = new StringBuilder();
        int promptTokens = 0, completionTokens = 0;
        decimal? cost = null;
        try
        {
            var (provider, apiKey, modelId) = await _providerModelResolver.ResolveAsync(
                hasOwnModel ? settings.InlineCompletionProviderId : settings.DefaultProviderId,
                hasOwnModel ? settings.InlineCompletionModelId : settings.DefaultModelId,
                settings,
                timeout.Token);
            var client = _llmClientFactory.CreateClient(provider.Kind);
            var call = new LlmCompletionRequest(provider, apiKey, modelId, messages, null, Temperature, InlineCompletionLimits.MaxOutputTokens);

            await foreach (var chunk in client.StreamChatAsync(call, timeout.Token))
            {
                if (!string.IsNullOrEmpty(chunk.ContentDelta)) answer.Append(chunk.ContentDelta);
                promptTokens = chunk.PromptTokens ?? promptTokens;
                completionTokens = chunk.CompletionTokens ?? completionTokens;
                // Far past anything that survives the cap: stop reading (this also ends the HTTP call).
                if (answer.Length > InlineCompletionLimits.MaxCompletionChars * 2) break;
            }

            if (promptTokens == 0) promptTokens = EstimateTokens(messages.Sum(m => m.Content.Length));
            if (completionTokens == 0) completionTokens = EstimateTokens(answer.Length);
            cost = UsageCostCalculator.Calculate(UsageCostCalculator.ResolvePricing(provider, modelId), promptTokens, completionTokens);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // the editor moved on; nothing to log or count
        }
        catch (OperationCanceledException)
        {
            var wait = _backoff.RecordFailure();
            _usage.RecordCall(promptTokens, completionTokens, cost, failed: true);
            _logger.LogWarning(
                "Inline completion timed out after {Timeout} ms; completions pause for {Backoff} s.",
                _options.Timeout.TotalMilliseconds, wait.TotalSeconds);
            return InlineCompletionResponse.Empty(InlineCompletionStatus.Timeout);
        }
        catch (Exception ex)
        {
            var wait = _backoff.RecordFailure((ex as LlmApiException)?.RetryAfter);
            _usage.RecordCall(promptTokens, completionTokens, cost, failed: true);
            LogFailure(ex, wait);
            return InlineCompletionResponse.Empty(InlineCompletionStatus.Error);
        }

        _backoff.RecordSuccess();
        _usage.RecordCall(promptTokens, completionTokens, cost, failed: false);
        return new InlineCompletionResponse(
            InlineCompletionPostProcessor.Clean(answer.ToString(), prefix, suffix),
            InlineCompletionStatus.Ok);
    }

    /// <summary>Kind and status only: provider bodies can echo the prompt, i.e. the user's code.</summary>
    private void LogFailure(Exception ex, TimeSpan wait)
    {
        if (ex is LlmApiException api)
        {
            _logger.LogWarning(
                "Inline completion failed ({Kind}, HTTP {Status}, {Attempts} attempt(s)); completions pause for {Backoff} s.",
                api.Kind, api.StatusCode?.ToString() ?? "none", api.Attempts, wait.TotalSeconds);
        }
        else
        {
            _logger.LogWarning(
                "Inline completion failed ({Type}); completions pause for {Backoff} s.",
                ex.GetType().Name, wait.TotalSeconds);
        }
    }

    /// <summary>Rough token count (4 characters per token) for providers that report no usage.</summary>
    private static int EstimateTokens(int characters) => (characters + 3) / 4;
}
