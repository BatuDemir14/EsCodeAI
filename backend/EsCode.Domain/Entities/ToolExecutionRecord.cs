using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class ToolExecutionRecord
{
    public string CallId { get; set; } = Guid.NewGuid().ToString("N");
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public string ResultContent { get; set; } = string.Empty;
    public bool Allowed { get; set; } = true;
    public bool Success { get; set; } = true;
    public long DurationMs { get; set; }

    /// <summary>
    /// Structured result for the app to render as a card (JSON), when the tool has one. Never part of what
    /// the model reads; that is <see cref="ResultContent"/>.
    /// </summary>
    public string? DisplayJson { get; set; }
}
