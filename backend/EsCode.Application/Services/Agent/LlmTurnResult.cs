using EsCode.Application.Models;

namespace EsCode.Application.Services.Agent;

/// <summary>What one streamed model call produced.</summary>
public sealed class LlmTurnResult
{
    public string Content { get; set; } = string.Empty;
    public List<LlmToolCall> ToolCalls { get; } = new();
    public string? StreamError { get; set; }
}
