using System.Text.RegularExpressions;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Which thinking request shape an Anthropic model takes. Source (read 2026-12-14):
/// https://platform.claude.com/docs/en/build-with-claude/thinking (per-model table) and
/// https://platform.claude.com/docs/en/build-with-claude/extended-thinking.
/// Claude 4.5 and older accept only <c>thinking: {type: "enabled", budget_tokens}</c>; Claude 4.6 and newer take
/// <c>thinking: {type: "adaptive"}</c> with <c>output_config.effort</c> (4.7 and newer reject a token budget).
/// A model id this table gets wrong is covered by the client's retry without the parameter.
/// </summary>
internal static partial class AnthropicThinkingRules
{
    private static readonly string[] BudgetOnlyPrefixes =
    [
        "claude-3-",
        "claude-opus-4-5",
        "claude-opus-4-1",
        "claude-sonnet-4-5",
        "claude-haiku-4-5"
    ];

    // claude-opus-4 / claude-sonnet-4, optionally "-0", optionally a snapshot date or "-latest".
    [GeneratedRegex(@"^claude-(opus|sonnet)-4(-0)?(-\d{8}|-latest)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Claude4Dot0();

    /// <summary>True for models that only know the fixed token budget (Claude 4.5 and older).</summary>
    public static bool UsesTokenBudget(string modelId)
    {
        var id = (modelId ?? string.Empty).Trim();
        return BudgetOnlyPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || Claude4Dot0().IsMatch(id);
    }

    /// <summary>
    /// Claude 4.7 and newer reject non-default sampling parameters on every request, so <c>temperature</c> is
    /// only sent to the older families (budget-only models and Claude 4.6).
    /// </summary>
    public static bool AcceptsTemperature(string modelId)
    {
        var id = (modelId ?? string.Empty).Trim();
        return UsesTokenBudget(id) ||
               id.StartsWith("claude-opus-4-6", StringComparison.OrdinalIgnoreCase) ||
               id.StartsWith("claude-sonnet-4-6", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Adds the thinking fields for <paramref name="level"/> to a request payload; nothing for off.</summary>
    public static void Apply(Dictionary<string, object?> payload, string modelId, ThinkingLevel level, int maxTokens)
    {
        if (level == ThinkingLevel.Off) return;

        int budget = ThinkingLevels.BudgetTokens(level);
        // Thinking counts toward max_tokens, so the answer keeps its own allowance on top of the budget.
        payload["max_tokens"] = maxTokens + budget;

        if (UsesTokenBudget(modelId))
        {
            payload["thinking"] = new { type = "enabled", budget_tokens = budget };
        }
        else
        {
            payload["thinking"] = new { type = "adaptive", display = "summarized" };
            payload["output_config"] = new { effort = ThinkingLevels.EffortName(level) };
        }
    }
}
