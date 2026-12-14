namespace EsCode.Application.Services.Agent;

/// <summary>Small text helpers shared by the agent turn pipeline.</summary>
public static class AgentText
{
    public const string PlanCompleteMarker = "[[PLAN_COMPLETE]]";
    public const string PlanReadyMarker = "[[PLAN_READY]]";

    public static string BuildTitle(string? prompt)
    {
        var clean = (prompt ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (string.IsNullOrWhiteSpace(clean)) return "New Chat";
        return clean.Length <= 44 ? clean : clean[..44] + "...";
    }

    public static string TruncateShort(string s, int max)
        => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "...";

    public static string StripPlanMarkers(string text) => text
        .Replace(PlanCompleteMarker, string.Empty, StringComparison.Ordinal)
        .Replace(PlanReadyMarker, string.Empty, StringComparison.Ordinal);
}
