using System.Text;
using System.Text.Json;

namespace EsCode.Tests.Llm;

/// <summary>
/// Builds Anthropic Messages API stream bodies for <see cref="FakeLlmHttpHandler"/>. Event and usage field names
/// follow the public documentation (prompt-caching and thinking pages, read 2026-12-14); they are NOT captured
/// from a live endpoint.
/// </summary>
public static class AnthropicSse
{
    public static string Text(string text, int inputTokens = 25, int outputTokens = 12, int cacheRead = 0, int cacheCreation = 0)
    {
        var sb = new StringBuilder();
        Start(sb, inputTokens, cacheRead, cacheCreation);
        Event(sb, new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } });
        Event(sb, new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text } });
        Event(sb, new { type = "content_block_stop", index = 0 });
        End(sb, outputTokens, "end_turn");
        return sb.ToString();
    }

    /// <summary>A thinking block (text + signature), then a redacted one, then a tool call.</summary>
    public static string ThinkingThenToolCall(string thinking, string signature, string redactedData, string toolName, string argsJson)
    {
        var sb = new StringBuilder();
        Start(sb, 40, 0, 0);
        Event(sb, new { type = "content_block_start", index = 0, content_block = new { type = "thinking", thinking = "", signature = "" } });
        Event(sb, new { type = "content_block_delta", index = 0, delta = new { type = "thinking_delta", thinking } });
        Event(sb, new { type = "content_block_delta", index = 0, delta = new { type = "signature_delta", signature } });
        Event(sb, new { type = "content_block_stop", index = 0 });
        Event(sb, new { type = "content_block_start", index = 1, content_block = new { type = "redacted_thinking", data = redactedData } });
        Event(sb, new { type = "content_block_stop", index = 1 });
        Event(sb, new { type = "content_block_start", index = 2, content_block = new { type = "tool_use", id = "toolu_1", name = toolName, input = new { } } });
        Event(sb, new { type = "content_block_delta", index = 2, delta = new { type = "input_json_delta", partial_json = argsJson } });
        Event(sb, new { type = "content_block_stop", index = 2 });
        End(sb, 30, "tool_use");
        return sb.ToString();
    }

    private static void Start(StringBuilder sb, int inputTokens, int cacheRead, int cacheCreation) => Event(sb, new
    {
        type = "message_start",
        message = new
        {
            id = "msg_1",
            role = "assistant",
            usage = new
            {
                input_tokens = inputTokens,
                cache_creation_input_tokens = cacheCreation,
                cache_read_input_tokens = cacheRead,
                output_tokens = 1
            }
        }
    });

    private static void End(StringBuilder sb, int outputTokens, string stopReason)
    {
        Event(sb, new { type = "message_delta", delta = new { stop_reason = stopReason }, usage = new { output_tokens = outputTokens } });
        Event(sb, new { type = "message_stop" });
    }

    private static void Event(StringBuilder sb, object payload) =>
        sb.Append("data: ").Append(JsonSerializer.Serialize(payload)).Append("\n\n");
}
