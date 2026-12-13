using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class LlmModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public int ContextWindow { get; set; } = 32768;
    public int MaxOutputTokens { get; set; } = 4096;
    public double DefaultTemperature { get; set; } = 0.2;
    public bool SupportsTools { get; set; } = true;
    public bool SupportsStreaming { get; set; } = true;
    public bool SupportsVision { get; set; } = false;
}
