using EsCode.Domain.Enums;

namespace EsCode.Application.Models;

/// <summary>Wire values and token budgets of <see cref="ThinkingLevel"/>.</summary>
public static class ThinkingLevels
{
    /// <summary>Parses "off" / "low" / "medium" / "high" (any casing). Unknown or missing values mean off.</summary>
    public static ThinkingLevel Parse(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "low" => ThinkingLevel.Low,
        "medium" => ThinkingLevel.Medium,
        "high" => ThinkingLevel.High,
        _ => ThinkingLevel.Off
    };

    /// <summary>"low" / "medium" / "high"; null for off.</summary>
    public static string? EffortName(ThinkingLevel level) => level switch
    {
        ThinkingLevel.Low => "low",
        ThinkingLevel.Medium => "medium",
        ThinkingLevel.High => "high",
        _ => null
    };

    /// <summary>Thinking token budget of a level (Low 2,000, Medium 8,000, High 24,000); 0 for off.</summary>
    public static int BudgetTokens(ThinkingLevel level) => level switch
    {
        ThinkingLevel.Low => 2_000,
        ThinkingLevel.Medium => 8_000,
        ThinkingLevel.High => 24_000,
        _ => 0
    };
}
