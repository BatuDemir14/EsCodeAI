using System.Text.Json;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services;

/// <summary>
/// P1.1 — Model yetenek profili ve tool-call argüman doğrulama adaptörü.
/// </summary>
public static class ModelCapabilityService
{
    public sealed record ModelProfile(
        bool SupportsTools,
        bool SupportsStreaming,
        int ContextWindow,
        int MaxOutputTokens);

    public static ModelProfile ResolveProfile(LlmProviderConfig provider, string modelId)
    {
        var modelInfo = provider.Models.FirstOrDefault(m =>
            string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));

        if (modelInfo is not null)
        {
            return new ModelProfile(
                modelInfo.SupportsTools,
                modelInfo.SupportsStreaming,
                Math.Max(4096, modelInfo.ContextWindow),
                Math.Max(512, modelInfo.MaxOutputTokens));
        }

        return new ModelProfile(
            SupportsTools: true,
            SupportsStreaming: true,
            ContextWindow: 32768,
            MaxOutputTokens: 4096);
    }

    public static bool TryValidateToolArgumentsJson(string? argumentsJson, out string? error)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            error = "Empty tool arguments; expected a valid JSON object.";
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = $"Expected JSON object for tool arguments, got {doc.RootElement.ValueKind}.";
                return false;
            }

            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            error = $"Malformed JSON arguments: {ex.Message}";
            return false;
        }
    }
}
