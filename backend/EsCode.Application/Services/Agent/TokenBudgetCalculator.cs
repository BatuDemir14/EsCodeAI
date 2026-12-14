using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Agent;

/// <summary>Splits a model context window into an input budget and an output token cap.</summary>
public static class TokenBudgetCalculator
{
    public static (int AvailableInputTokens, int MaxOutputTokens) Calculate(
        int contextWindow,
        int? modelMaxOutputTokens,
        int userDesiredMaxTokens)
    {
        int window = contextWindow > 0 ? contextWindow : 32768;
        int modelCap = modelMaxOutputTokens is > 0
            ? modelMaxOutputTokens.Value
            : (userDesiredMaxTokens > 0 ? userDesiredMaxTokens : 4096);
        int desired = userDesiredMaxTokens > 0 ? userDesiredMaxTokens : modelCap;

        int maxWindowShareForOut = Math.Max(128, (int)(window * 0.40));
        int maxOut = Math.Min(Math.Min(desired, modelCap), maxWindowShareForOut);
        maxOut = Math.Clamp(maxOut, Math.Min(128, window / 4), Math.Max(128, window - 256));

        int safetyReserve = Math.Clamp((int)(window * 0.12), 128, 2048);
        int availableInput = Math.Max(256, window - maxOut - safetyReserve);

        if (availableInput + maxOut > window)
        {
            availableInput = Math.Max(128, window - maxOut);
        }

        return (availableInput, maxOut);
    }

    /// <summary>
    /// Thinking tokens are output the model produces on top of the visible answer, so a turn that asks for
    /// thinking gives up that much input budget (never more than half of it).
    /// </summary>
    public static int ReserveForThinking(int availableInputTokens, ThinkingLevel level)
    {
        int reserve = ThinkingLevels.BudgetTokens(level);
        return reserve <= 0 ? availableInputTokens : Math.Max(availableInputTokens / 2, availableInputTokens - reserve);
    }

    public static (int AvailableInputTokens, int MaxOutputTokens) Resolve(
        LlmProviderConfig provider,
        string modelId,
        AppSettings settings)
    {
        var modelInfo = provider.Models.FirstOrDefault(m =>
            string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

        return Calculate(
            modelInfo?.ContextWindow ?? 32768,
            modelInfo?.MaxOutputTokens,
            settings.DefaultMaxTokens);
    }
}
