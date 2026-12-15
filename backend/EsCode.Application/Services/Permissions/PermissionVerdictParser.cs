using System.Text.Json;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// Reads the evaluator's answer against the strict schema <c>{"verdict": "in_scope_safe"|"out_of_scope"|"risky",
/// "reason": "..."}</c>: exactly these two properties, a known verdict and a non-empty reason. A single surrounding
/// Markdown code fence is tolerated; anything else (prose around the object, extra or duplicate properties, other
/// types) is no answer, and the caller asks the user.
/// </summary>
public static class PermissionVerdictParser
{
    public const int MaxAnswerChars = 4_000;
    private const int MaxReasonChars = 500;

    public static PermissionEvaluation? TryParse(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer) || answer.Length > MaxAnswerChars) return null;
        var text = StripFence(answer.Trim());
        if (!text.StartsWith('{') || !text.EndsWith('}')) return null;

        JsonElement root;
        try
        {
            root = JsonElement.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }

        if (root.ValueKind != JsonValueKind.Object) return null;
        var properties = root.EnumerateObject().ToList();
        if (properties.Count != 2) return null;
        if (!root.TryGetProperty("verdict", out var verdictElement) || verdictElement.ValueKind != JsonValueKind.String) return null;
        if (!root.TryGetProperty("reason", out var reasonElement) || reasonElement.ValueKind != JsonValueKind.String) return null;

        var verdict = verdictElement.GetString() switch
        {
            "in_scope_safe" => PermissionVerdict.InScopeSafe,
            "out_of_scope" => PermissionVerdict.OutOfScope,
            "risky" => PermissionVerdict.Risky,
            _ => (PermissionVerdict?)null
        };
        var reason = reasonElement.GetString()?.Trim();
        if (verdict is null || string.IsNullOrEmpty(reason) || reason.Length > MaxReasonChars) return null;
        return new PermissionEvaluation(verdict.Value, reason);
    }

    private static string StripFence(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal) || !text.EndsWith("```", StringComparison.Ordinal) || text.Length < 6) return text;
        var inner = text[3..^3];
        var newline = inner.IndexOf('\n');
        if (newline < 0) return inner.Trim();
        var language = inner[..newline].Trim();
        return language.Length == 0 || language.Equals("json", StringComparison.OrdinalIgnoreCase) ? inner[(newline + 1)..].Trim() : text;
    }
}
