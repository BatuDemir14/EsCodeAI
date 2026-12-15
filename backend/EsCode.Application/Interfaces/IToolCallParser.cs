using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Extracts tool calls and code blocks from model output.</summary>
public interface IToolCallParser
{
    /// <summary>Returns the native tool calls, or the text-protocol calls parsed from <paramref name="content"/> when there are none.</summary>
    List<LlmToolCall> ResolveToolCalls(IReadOnlyList<LlmToolCall> nativeToolCalls, string content);

    /// <summary>Parses <c>&lt;tool_call&gt;{...}&lt;/tool_call&gt;</c> blocks; malformed blocks are skipped.</summary>
    List<LlmToolCall> ParseTextProtocol(string content);

    /// <summary>True when the text holds a fenced code block large enough to be a file dumped into chat.</summary>
    bool ContainsSubstantialCodeFence(string text);

    /// <summary>Splits an inline-edit answer into the fenced replacement code and the trailing explanation.</summary>
    (string Code, string Explanation) ExtractCodeBlock(string text);
}
