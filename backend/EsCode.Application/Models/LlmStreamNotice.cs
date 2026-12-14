namespace EsCode.Application.Models;

/// <summary>Out-of-band information an LLM client reports while streaming.</summary>
public enum LlmStreamNotice
{
    /// <summary>The endpoint rejected native tool calling; this request runs on the &lt;tool_call&gt; text protocol.</summary>
    TextToolProtocolFallback,

    /// <summary>The endpoint rejected the thinking / reasoning parameter; this request was re-sent without it.</summary>
    ThinkingUnsupported
}
