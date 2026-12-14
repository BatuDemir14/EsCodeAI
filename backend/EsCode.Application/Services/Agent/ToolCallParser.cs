using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Turns a model response into tool calls. Native (structured) tool calls win; when the model produced
/// none, the <c>&lt;tool_call&gt;{...}&lt;/tool_call&gt;</c> text protocol is parsed from the content.
/// The parser does not validate tool names or permissions: that is the tool broker's job.
/// </summary>
public sealed class ToolCallParser : IToolCallParser
{
    private static readonly Regex TextProtocolRegex = new(
        @"<tool_call>\s*(\{[\s\S]*?\})\s*</tool_call>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public List<LlmToolCall> ResolveToolCalls(IReadOnlyList<LlmToolCall> nativeToolCalls, string content)
    {
        var calls = new List<LlmToolCall>(nativeToolCalls);
        if (calls.Count == 0 && content.Length > 0)
        {
            calls.AddRange(ParseTextProtocol(content));
        }
        return calls;
    }

    public List<LlmToolCall> ParseTextProtocol(string content)
    {
        var results = new List<LlmToolCall>();
        foreach (Match match in TextProtocolRegex.Matches(content))
        {
            try
            {
                using var doc = JsonDocument.Parse(match.Groups[1].Value);
                if (doc.RootElement.TryGetProperty("name", out var nameProp))
                {
                    var name = nameProp.GetString() ?? string.Empty;
                    var argsJson = doc.RootElement.TryGetProperty("arguments", out var argsProp)
                        ? (argsProp.ValueKind == JsonValueKind.String ? argsProp.GetString() ?? "{}" : argsProp.GetRawText())
                        : "{}";
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        results.Add(new LlmToolCall(Guid.NewGuid().ToString("N")[..12], name, argsJson));
                    }
                }
            }
            catch
            {
                // Ignore malformed block
            }
        }
        return results;
    }

    public bool ContainsSubstantialCodeFence(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int firstFence = text.IndexOf("```", StringComparison.Ordinal);
        if (firstFence < 0) return false;
        int secondFence = text.IndexOf("```", firstFence + 3, StringComparison.Ordinal);
        if (secondFence < 0)
        {
            return text.Length - firstFence > 220;
        }
        var snippet = text.Substring(firstFence, secondFence - firstFence);
        return snippet.Count(c => c == '\n') >= 5;
    }

    public (string Code, string Explanation) ExtractCodeBlock(string text)
    {
        var fenceStart = text.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart < 0)
        {
            return (text, "Applied inline edit.");
        }

        var firstNewLine = text.IndexOf('\n', fenceStart);
        if (firstNewLine < 0)
        {
            return (text.Trim('`'), "Applied inline edit.");
        }

        var fenceEnd = text.IndexOf("```", firstNewLine + 1, StringComparison.Ordinal);
        if (fenceEnd < 0)
        {
            return (text[(firstNewLine + 1)..].TrimEnd(), "Applied inline edit.");
        }

        var code = text[(firstNewLine + 1)..fenceEnd].TrimEnd('\r', '\n');
        var explanation = text[(fenceEnd + 3)..].Trim();
        return (code, string.IsNullOrWhiteSpace(explanation) ? "Applied inline edit." : explanation);
    }
}
