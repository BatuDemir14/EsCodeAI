namespace EsCode.Application.Services.Agent;

/// <summary>
/// The provider's optional fallback model (Model Studio, <c>FallbackModel</c>): when a call is still overloaded
/// (503 "high demand") after the client's retries and nothing was streamed yet, the turn retries once with it
/// and keeps using it, so the stored answer and its usage name the model that really answered.
/// </summary>
public static class OverloadFallback
{
    /// <summary>False when no fallback is configured, it is the model that failed, or the turn already used it.</summary>
    public static bool TryGetModel(AgentTurnState state, out string model)
    {
        model = state.Provider.FallbackModel?.Trim() ?? string.Empty;
        return !state.UsedOverloadFallback &&
               model.Length > 0 &&
               !string.Equals(model, state.ModelId, StringComparison.OrdinalIgnoreCase);
    }

    public static string Notice(string overloadedModel, string fallbackModel) =>
        $"{overloadedModel} yoğun; {fallbackModel} ile devam edildi.";
}
