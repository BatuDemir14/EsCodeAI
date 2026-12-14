namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>Decides when a conversation is full enough to summarise its oldest part.</summary>
public static class CompactionTrigger
{
    public const int MinThresholdPercent = 10;
    public const int MaxThresholdPercent = 100;

    /// <summary>Fewer old messages than this are not worth a model call.</summary>
    public const int MinMessagesToCompact = 4;

    /// <summary>True when the estimated request uses more than the given share of the input budget.</summary>
    public static bool IsOverThreshold(int estimatedInputTokens, int availableInputBudget, int thresholdPercent)
    {
        if (availableInputBudget <= 0) return false;
        int percent = Math.Clamp(thresholdPercent, MinThresholdPercent, MaxThresholdPercent);
        return (long)estimatedInputTokens * 100 > (long)availableInputBudget * percent;
    }

    /// <summary>Output cap of the summary call: an eighth of the input budget, between 256 and 1500 tokens.</summary>
    public static int SummaryMaxTokens(int availableInputBudget) => Math.Clamp(availableInputBudget / 8, 256, 1500);

    /// <summary>
    /// A summary must replace clearly more text than it adds; otherwise a conversation whose newest messages
    /// alone fill the budget would be summarised again on every turn.
    /// </summary>
    public static bool IsWorthCompacting(int messageCount, int messageTokens, int availableInputBudget) =>
        messageCount >= MinMessagesToCompact && messageTokens >= 2 * SummaryMaxTokens(availableInputBudget);
}
