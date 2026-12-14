using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class LlmProviderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public LlmProviderKind Kind { get; set; } = LlmProviderKind.OpenAiCompatible;
    public string BaseUrl { get; set; } = "http://127.0.0.1:1234/v1";
    public string EncryptedApiKey { get; set; } = string.Empty;
    public bool HasApiKey => !string.IsNullOrWhiteSpace(EncryptedApiKey);
    public bool IsLocal { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public string DefaultModel { get; set; } = string.Empty;

    /// <summary>
    /// Optional model of this provider used once when a call stays overloaded (503) after the retries; empty = off.
    /// </summary>
    public string? FallbackModel { get; set; }

    /// <summary>
    /// The account uses the provider's free tier (e.g. Gemini API free tier): cost estimates are 0 instead of the
    /// list price, unless a model has its own price in Model Studio.
    /// </summary>
    public bool IsFreeTier { get; set; }
    public List<LlmModelInfo> Models { get; set; } = new();
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
