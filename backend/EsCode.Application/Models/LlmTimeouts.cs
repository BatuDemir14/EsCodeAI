using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Models;

/// <summary>How long a chat request may wait for the provider's first byte.</summary>
public static class LlmTimeouts
{
    public const int DefaultFirstByteSeconds = 120;
    public const int MinFirstByteSeconds = 15;
    public const int MaxFirstByteSeconds = 600;

    /// <summary>
    /// The configured first-byte timeout (clamped to 15-600 s; 0 or missing means the 120 s default), scaled for
    /// thinking: x1.5 for low, x2 for medium, x3 for high, never above 600 s. A thinking model can spend
    /// minutes on its reasoning (especially after tool results) before the first byte of the answer.
    /// </summary>
    public static TimeSpan FirstByte(AppSettings settings, ThinkingLevel thinking)
    {
        var configured = settings.LlmFirstByteTimeoutSeconds <= 0
            ? DefaultFirstByteSeconds
            : Math.Clamp(settings.LlmFirstByteTimeoutSeconds, MinFirstByteSeconds, MaxFirstByteSeconds);
        var factor = thinking switch
        {
            ThinkingLevel.Low => 1.5,
            ThinkingLevel.Medium => 2.0,
            ThinkingLevel.High => 3.0,
            _ => 1.0
        };
        return TimeSpan.FromSeconds(Math.Min(MaxFirstByteSeconds, Math.Round(configured * factor)));
    }
}
