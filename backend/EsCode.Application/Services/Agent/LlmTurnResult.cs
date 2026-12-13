using EsCode.Application.Models;

namespace EsCode.Application.Services.Agent;

/// <summary>What one streamed model call produced.</summary>
public sealed class LlmTurnResult
{
    public string Content { get; set; } = string.Empty;
    public List<LlmToolCall> ToolCalls { get; } = new();

    /// <summary>Set when the model call failed; the turn ends with an <c>error</c> event built from it.</summary>
    public AgentErrorInfo? Error { get; set; }

    /// <summary>Raw provider/transport detail of <see cref="Error"/>.</summary>
    public string? StreamError => Error?.Detail;
}
