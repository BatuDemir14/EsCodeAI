
namespace EsCode.Application.Services.Agent;

/// <summary>User-visible notices and model prompts used when a turn is closed early or ends without text.</summary>
public static class TurnClosingText
{
    public const string RoundBudgetNotice =
        "\n\n> ⚠️ **Maksimum güvenlik tur sınırına ulaşıldı:** Kalan adımlar için devam butonunu kullanabilirsiniz.";

    /// <summary>Note appended after the status summary of a write-capable turn whose budget ran out.</summary>
    public static string BudgetNotice(AgentTurnState state) =>
        state.StopReason == TurnStopReasons.ToolCallLimit
            ? $"\n\n> ⚠️ **Araç çağrısı sınırına ulaşıldı:** Bu turda en fazla {state.Limits.MaxToolCalls} araç çağrısı çalıştırılabilir. Kalan adımlar için devam edebilirsiniz."
            : RoundBudgetNotice;

}
