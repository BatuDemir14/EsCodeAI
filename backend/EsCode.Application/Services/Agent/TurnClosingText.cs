using EsCode.Application.Models;

namespace EsCode.Application.Services.Agent;

/// <summary>User-visible notices and model prompts used when a turn is closed early or ends without text.</summary>
public static class TurnClosingText
{
    public const string RoundBudgetNotice =
        "\n\n> ⚠️ **Maksimum güvenlik tur sınırına ulaşıldı:** Kalan adımlar için devam butonunu kullanabilirsiniz.";

    public const string EmptyResponseNotice =
        "> ⚠️ **Model boş yanıt döndürdü:** Yanıt metni üretilmedi. İsteği yeniden gönderebilir veya farklı bir model deneyebilirsiniz.";

    /// <summary>Note appended after the status summary of a write-capable turn whose budget ran out.</summary>
    public static string BudgetNotice(AgentTurnState state) =>
        state.StopReason == TurnStopReasons.ToolCallLimit
            ? $"\n\n> ⚠️ **Araç çağrısı sınırına ulaşıldı:** Bu turda en fazla {state.Limits.MaxToolCalls} araç çağrısı çalıştırılabilir. Kalan adımlar için devam edebilirsiniz."
            : RoundBudgetNotice;


    /// <summary>
    /// A turn that ends without any answer text reads as "nothing happened" and invites sending the same
    /// request again; this returns the note that explains it (and records the reason), or null when the
    /// turn has text or already has a stop reason.
    /// </summary>
    public static AgentStreamEvent? ExplainEmptyAnswer(AgentTurnState state)
    {
        if (state.WasCancelled || state.StopReason is not null || !string.IsNullOrWhiteSpace(state.FullAssistantText.ToString()))
        {
            return null;
        }

        state.StopReason = TurnStopReasons.EmptyResponse;
        return state.AppendDelta(EmptyResponseNotice);
    }
}
