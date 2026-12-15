namespace EsCode.Application.Models;

/// <summary>Values of <see cref="LlmStreamChunk.FinishReason"/> that callers act on.</summary>
public static class LlmFinishReasons
{
    /// <summary>The answer hit the output token limit and is cut off (OpenAI <c>length</c>, Anthropic <c>max_tokens</c>).</summary>
    public const string Length = "length";
}
