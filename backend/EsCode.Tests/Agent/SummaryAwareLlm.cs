using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent;

/// <summary>
/// Scripted model that tells summary calls (recognised by the summariser's system prompt) from normal turn
/// calls, so a test can make the summary succeed, fail or hang while the conversation itself keeps answering.
/// </summary>
public sealed class SummaryAwareLlm : ILlmClient
{
    private readonly object _gate = new();

    public List<LlmCompletionRequest> SummaryRequests { get; } = new();
    public List<LlmCompletionRequest> TurnRequests { get; } = new();

    public string SummaryText { get; set; } =
        "## User goal\n- build the order service\n## Decisions made\n- keep SQLite\n## Files changed\n-\n## Completed steps\n- scaffolding\n## Remaining steps\n- tests\n## Known errors\n-";

    /// <summary>When set, every summary call throws it.</summary>
    public Exception? SummaryFailure { get; set; }

    /// <summary>When true, a summary call never answers until it is cancelled.</summary>
    public bool SummaryHangs { get; set; }

    public Func<int, string> TurnAnswer { get; set; } = i => $"answer {i}";

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        bool isSummary = request.Messages.Count > 0 && request.Messages[0].Content == ConversationSummarizer.SystemPrompt;
        int turnIndex;
        lock (_gate)
        {
            (isSummary ? SummaryRequests : TurnRequests).Add(request);
            turnIndex = TurnRequests.Count;
        }

        await Task.Yield();

        if (!isSummary)
        {
            yield return new LlmStreamChunk(ContentDelta: TurnAnswer(turnIndex), PromptTokens: 0, CompletionTokens: 20);
            yield break;
        }

        if (SummaryHangs)
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        if (SummaryFailure is not null)
        {
            throw SummaryFailure;
        }
        yield return new LlmStreamChunk(ContentDelta: SummaryText, PromptTokens: 900, CompletionTokens: 120);
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
        LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "Mock OK", 1L));
}
