using EsCode.Application.Models;
using EsCode.Domain.Enums;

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

    /// <summary>Note shown before the closing answer of a read-only turn whose budget ran out.</summary>
    public static string ReadOnlyBudgetNotice(AgentTurnState state) =>
        state.StopReason == TurnStopReasons.ToolCallLimit
            ? $"> ⚠️ **Araç çağrısı sınırına ulaşıldı:** Bu turda en fazla {state.Limits.MaxToolCalls} araç çağrısı çalıştırılabilir; yanıt o ana kadar toplanan bilgilerle yazıldı."
            : "> ⚠️ **Tur sınırına ulaşıldı:** Araç çağrıları durduruldu; yanıt o ana kadar toplanan bilgilerle yazıldı.";

    /// <summary>What the model is told in the tool-less closing call of a stopped read-only turn.</summary>
    public static string ReadOnlyClosingPrompt(AgentTurnState state) =>
        state.Mode.ModeType == AgentModeType.Plan
            ? "TOOL BUDGET SPENT: Tools are no longer available in this turn. Do NOT call or mention any tool. Using only the workspace evidence gathered above, write the complete final implementation plan now in the required Markdown structure. State briefly what could not be inspected."
            : "TOOL BUDGET SPENT: Tools are no longer available in this turn. Do NOT call or mention any tool. Answer the user's request now, in the user's language, using only the information gathered above. State briefly what could not be inspected.";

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
