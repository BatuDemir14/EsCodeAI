using System.Collections.Concurrent;
using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Pricing;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>
/// Summarises the oldest messages of a session and stores the summary next to them. A failed or timed-out
/// summary call changes nothing: the caller keeps the budget trimming of <see cref="ConversationHistoryBuilder"/>.
/// </summary>
public sealed class ChatCompactor : IChatCompactor
{
    public const string NothingToCompactMessage = "Özetlenecek kadar eski mesaj yok.";
    public const string FailedMessage = "Sohbet özetlenemedi; eski mesajlar kırpılarak devam ediliyor.";
    public const string BusyMessage = "Bu sohbet zaten özetleniyor.";

    /// <summary>After a failed summary call the session must grow by this many messages before the next automatic attempt.</summary>
    public const int MessagesBeforeRetry = 4;

    private const int MaxListedFiles = 200;

    private readonly IChatRepository _chatRepository;
    private readonly ISettingsService _settingsService;
    private readonly IProviderModelResolver _providerModelResolver;
    private readonly IContextEngine _contextEngine;
    private readonly IAuditRepository _auditRepository;
    private readonly ConversationSummarizer _summarizer;
    private readonly ConcurrentDictionary<string, int> _failedAtMessageCount = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);

    /// <summary>How long a summary call may take before the turn continues without it.</summary>
    public TimeSpan SummaryTimeout { get; set; } = TimeSpan.FromSeconds(90);

    public ChatCompactor(
        IChatRepository chatRepository,
        ISettingsService settingsService,
        IProviderModelResolver providerModelResolver,
        IContextEngine contextEngine,
        IAuditRepository auditRepository,
        ConversationSummarizer summarizer)
    {
        _chatRepository = chatRepository;
        _settingsService = settingsService;
        _providerModelResolver = providerModelResolver;
        _contextEngine = contextEngine;
        _auditRepository = auditRepository;
        _summarizer = summarizer;
    }

    public ChatCompactionPlan? PlanForTurn(ChatSession session, int fixedTokens, int availableInputBudget, AppSettings settings)
    {
        if (!settings.AutoCompactEnabled || session.Messages.Count < 2) return null;

        if (_failedAtMessageCount.TryGetValue(session.Id, out var failedAt) &&
            session.Messages.Count < failedAt + MessagesBeforeRetry)
        {
            return null;
        }

        var prior = session.Messages.Take(session.Messages.Count - 1).ToList();
        var range = CompactionRangeSelector.Select(prior);
        if (range.IsEmpty) return null;

        int historyTokens = prior.Where(m => !m.IsCompacted).Sum(RequestTokens);
        bool isFull =
            CompactionTrigger.IsOverThreshold(fixedTokens + historyTokens, availableInputBudget, settings.CompactionThresholdPercent)
            // The history builder would start dropping the oldest messages: summarise them instead.
            || historyTokens > HistoryBudget.Split(availableInputBudget, fixedTokens).ChatHistory;
        if (!isFull) return null;

        return CompactionTrigger.IsWorthCompacting(range.Messages.Count, range.Messages.Sum(RequestTokens), availableInputBudget)
            ? new ChatCompactionPlan(session, range, availableInputBudget)
            : null;
    }

    public async Task<ChatCompactionResult> CompactSessionAsync(string sessionId, CancellationToken ct = default)
    {
        var session = await _chatRepository.GetSessionAsync(sessionId, ct);
        if (session is null) return new ChatCompactionResult(ChatCompactionStatus.SessionNotFound);

        var range = CompactionRangeSelector.Select(session.Messages);
        if (range.Messages.Count < 2)
        {
            return new ChatCompactionResult(ChatCompactionStatus.NothingToCompact, Message: NothingToCompactMessage);
        }

        var settings = await _settingsService.GetSettingsAsync(ct);
        int inputBudget;
        try
        {
            var (provider, _, modelId) = await _providerModelResolver.ResolveAsync(session.ProviderId, session.ModelId, settings, ct);
            inputBudget = TokenBudgetCalculator.Resolve(provider, modelId, settings).AvailableInputTokens;
        }
        catch (InvalidOperationException ex)
        {
            return await FailAsync(session, ex, automatic: false);
        }

        return await CompactAsync(
            new ChatCompactionPlan(session, range, inputBudget, Manual: true), session.ProviderId, session.ModelId, settings, ct);
    }

    public async Task<ChatCompactionResult> CompactAsync(
        ChatCompactionPlan plan,
        string? sessionProviderId,
        string? sessionModelId,
        AppSettings settings,
        CancellationToken ct = default)
    {
        var session = plan.Session;
        if (!_inFlight.TryAdd(session.Id, 0))
        {
            return new ChatCompactionResult(ChatCompactionStatus.Busy, Message: BusyMessage);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(SummaryTimeout);
            var stopwatch = Stopwatch.StartNew();

            // A dedicated (cheaper) summary model from the settings wins; otherwise the session's own model.
            bool useSummaryModel = !string.IsNullOrWhiteSpace(settings.CompactionModelId);
            var (provider, apiKey, modelId) = await _providerModelResolver.ResolveAsync(
                useSummaryModel ? settings.CompactionProviderId : sessionProviderId,
                useSummaryModel ? settings.CompactionModelId : sessionModelId,
                settings,
                timeout.Token);

            var summary = await _summarizer.SummarizeAsync(
                provider, apiKey, modelId, settings, plan.Range,
                CompactionTrigger.SummaryMaxTokens(plan.AvailableInputBudget), timeout.Token);

            var message = BuildSummaryMessage(plan, summary, provider, modelId, stopwatch.Elapsed);
            var replaced = plan.Range.PreviousSummary is null
                ? plan.Range.Messages.ToList()
                : plan.Range.Messages.Append(plan.Range.PreviousSummary).ToList();

            await StoreAsync(session, message, replaced);
            _failedAtMessageCount.TryRemove(session.Id, out _);

            await LogAsync("Compacted", allowed: true,
                $"session={session.Id} messages={plan.Range.Messages.Count} model={modelId} tok={summary.PromptTokens}+{summary.CompletionTokens} manual={plan.Manual}");

            return new ChatCompactionResult(
                ChatCompactionStatus.Compacted,
                message,
                replaced.Select(m => m.Id).ToList(),
                ContextUsedTokens: message.ContextUsedTokens,
                ContextLimitTokens: message.ContextLimitTokens);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return await FailAsync(session, ex, automatic: !plan.Manual);
        }
        finally
        {
            _inFlight.TryRemove(session.Id, out _);
        }
    }

    private async Task<ChatCompactionResult> FailAsync(ChatSession session, Exception ex, bool automatic)
    {
        if (automatic)
        {
            _failedAtMessageCount[session.Id] = session.Messages.Count;
        }

        var reason = ex is OperationCanceledException ? $"timed out after {SummaryTimeout.TotalSeconds:0}s" : ex.Message;
        await LogAsync("SummaryFailed", allowed: false, $"session={session.Id} automatic={automatic} reason={AgentText.TruncateShort(reason, 300)}");
        return new ChatCompactionResult(ChatCompactionStatus.Failed, Message: FailedMessage);
    }

    /// <summary>Flags the replaced messages, stores everything in one transaction and mirrors it in the loaded session.</summary>
    private async Task StoreAsync(ChatSession session, ChatMessage summary, List<ChatMessage> replaced)
    {
        foreach (var m in replaced) m.IsCompacted = true;
        try
        {
            await _chatRepository.ApplyCompactionAsync(summary, replaced, CancellationToken.None);
        }
        catch
        {
            foreach (var m in replaced) m.IsCompacted = false;
            throw;
        }

        int lastReplaced = session.Messages.FindLastIndex(m => m.IsCompacted && !CompactionRangeSelector.IsSummary(m));
        session.Messages.Insert(lastReplaced + 1, summary);
    }

    private ChatMessage BuildSummaryMessage(
        ChatCompactionPlan plan,
        ConversationSummary summary,
        LlmProviderConfig provider,
        string modelId,
        TimeSpan elapsed)
    {
        var range = plan.Range;
        var files = CollectFiles(range);
        var content = files.Count == 0
            ? summary.Text
            : $"{summary.Text}\n\n[Files changed in the summarised part, from the stored diffs: {string.Join(", ", files)}]";

        var message = new ChatMessage
        {
            SessionId = plan.Session.Id,
            Role = ChatMessage.SummaryRole,
            Content = content,
            ModeId = range.Messages[^1].ModeId,
            ModelId = modelId,
            PromptTokens = summary.PromptTokens,
            CompletionTokens = summary.CompletionTokens,
            CacheReadTokens = summary.CacheReadTokens,
            CacheCreationTokens = summary.CacheCreationTokens,
            EstimatedCostUsd = UsageCostCalculator.Calculate(
                UsageCostCalculator.ResolvePricing(provider, modelId),
                summary.PromptTokens,
                summary.CompletionTokens,
                summary.CacheReadTokens,
                summary.CacheCreationTokens),
            DurationSeconds = Math.Max(1, (int)Math.Round(elapsed.TotalSeconds)),
            CreatedAtUtc = PlaceAfter(plan.Session, range.Messages[^1]),
            CompactedAtUtc = DateTime.UtcNow,
            CompactedMessageCount = range.Messages.Count + (range.PreviousSummary?.CompactedMessageCount ?? 0),
            CompactedFiles = files
        };

        if (plan.Manual)
        {
            ApplyContextEstimate(plan, message);
        }
        return message;
    }

    /// <summary>
    /// Outside a turn the system prompt is not known, so the new context size is the last measured one minus
    /// what the summary replaced. Left unset when no turn of the session recorded a size.
    /// </summary>
    private void ApplyContextEstimate(ChatCompactionPlan plan, ChatMessage summary)
    {
        var lastMeasured = plan.Session.Messages.LastOrDefault(m => m.ContextUsedTokens is > 0 && m.ContextLimitTokens is > 0);
        if (lastMeasured is null) return;

        int removed = plan.Range.Messages.Sum(RequestTokens) + (plan.Range.PreviousSummary is null ? 0 : RequestTokens(plan.Range.PreviousSummary));
        int summaryTokens = RequestTokens(summary);
        summary.ContextUsedTokens = Math.Max(summaryTokens, lastMeasured.ContextUsedTokens!.Value - removed + summaryTokens);
        summary.ContextLimitTokens = lastMeasured.ContextLimitTokens;
    }

    /// <summary>Paths from the stored diffs of the replaced messages, on top of those the previous summary already listed.</summary>
    private static List<string> CollectFiles(CompactionRange range)
    {
        var files = new List<string>(range.PreviousSummary?.CompactedFiles ?? new List<string>());
        foreach (var path in range.Messages.SelectMany(m => m.CreatedDiffs).Select(d => d.RelativePath))
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            files.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
            files.Add(path);
        }
        return files.Count > MaxListedFiles ? files.GetRange(files.Count - MaxListedFiles, MaxListedFiles) : files;
    }

    /// <summary>
    /// Messages are read back ordered by creation time, so the summary gets a time between the last message it
    /// replaces and the first one that stays.
    /// </summary>
    private static DateTime PlaceAfter(ChatSession session, ChatMessage lastReplaced)
    {
        var next = session.Messages
            .SkipWhile(m => !ReferenceEquals(m, lastReplaced))
            .Skip(1)
            .FirstOrDefault(m => !CompactionRangeSelector.IsSummary(m));
        var after = lastReplaced.CreatedAtUtc;
        if (next is null || next.CreatedAtUtc <= after.AddTicks(1))
        {
            return after.AddTicks(1);
        }
        return after.AddTicks((next.CreatedAtUtc - after).Ticks / 2);
    }

    /// <summary>Tokens a stored message takes in a request, as the history builder counts them.</summary>
    private int RequestTokens(ChatMessage m)
    {
        var text = CompactionRangeSelector.IsSummary(m) ? PriorMessageFormatter.FormatSummary(m) : PriorMessageFormatter.Format(m);
        int tokens = _contextEngine.EstimateTokens(text);
        return 8 + (CompactionRangeSelector.IsSummary(m) ? tokens : Math.Min(tokens, HistoryBudget.MaxPriorMessageTokens));
    }

    private async Task LogAsync(string action, bool allowed, string details)
    {
        try
        {
            await _auditRepository.LogAsync(
                new AuditLogEntry { Category = "Compaction", Action = action, Allowed = allowed, Details = details },
                CancellationToken.None);
        }
        catch
        {
            // Logging must never fail a turn.
        }
    }
}
