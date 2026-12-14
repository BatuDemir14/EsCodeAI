using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Builds the JSON body of an Anthropic <c>/v1/messages</c> request, including prompt-cache breakpoints
/// (<c>cache_control: {"type": "ephemeral"}</c>; at most four per request) on the last tool, on the part of
/// the system prompt that never changes, on the last prior-conversation message and on the last message.
/// Shape per https://platform.claude.com/docs/en/build-with-claude/prompt-caching (read 2026-12-14).
/// </summary>
internal static class AnthropicRequestBuilder
{
    public const int MaxCacheBreakpoints = 4;

    public static string BuildBody(LlmCompletionRequest request, bool includeThinking)
    {
        var thinking = includeThinking ? request.Thinking : ThinkingLevel.Off;
        bool cacheConversation = request.Messages.Any(m => m.CacheBreakpoint || m.CacheablePrefixLength is > 0);
        int breakpointsLeft = MaxCacheBreakpoints;

        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.ModelId,
            ["max_tokens"] = request.MaxTokens
        };

        // Thinking is incompatible with a custom temperature, and Claude 4.7+ rejects one on every request.
        if (thinking == ThinkingLevel.Off && AnthropicThinkingRules.AcceptsTemperature(request.ModelId))
        {
            payload["temperature"] = request.Temperature;
        }

        if (request.Tools is { Count: > 0 })
        {
            var tools = new JsonArray();
            foreach (var t in request.Tools)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["input_schema"] = JsonSerializer.SerializeToNode(t.ParametersSchema)
                });
            }
            // Tools render first, so a breakpoint on the last one caches every tool definition.
            ((JsonObject)tools[^1]!)["cache_control"] = CacheControl();
            breakpointsLeft--;
            payload["tools"] = tools;
        }

        var system = BuildSystemBlocks(request.Messages, ref breakpointsLeft);
        if (system.Count > 0)
        {
            payload["system"] = system;
        }

        payload["messages"] = BuildMessages(request.Messages, cacheConversation, breakpointsLeft);
        payload["stream"] = true;
        AnthropicThinkingRules.Apply(payload, request.ModelId, thinking, request.MaxTokens);

        return JsonSerializer.Serialize(payload);
    }

    private static JsonObject CacheControl() => new() { ["type"] = "ephemeral" };

    /// <summary>
    /// One text block per system message; a message with a stable prefix becomes a cached block (the prefix,
    /// byte for byte) followed by an uncached block with the per-turn rest.
    /// </summary>
    private static JsonArray BuildSystemBlocks(List<LlmChatMessage> messages, ref int breakpointsLeft)
    {
        var blocks = new JsonArray();
        foreach (var m in messages.Where(m => m.Role == "system"))
        {
            int stable = Math.Clamp(m.CacheablePrefixLength ?? 0, 0, m.Content.Length);
            if (stable > 0 && breakpointsLeft > 0 && !string.IsNullOrWhiteSpace(m.Content[..stable]))
            {
                blocks.Add(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = m.Content[..stable],
                    ["cache_control"] = CacheControl()
                });
                breakpointsLeft--;
                AddText(blocks, m.Content[stable..]);
            }
            else
            {
                AddText(blocks, m.Content);
            }
        }
        return blocks;
    }

    private static void AddText(JsonArray blocks, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            blocks.Add(new JsonObject { ["type"] = "text", ["text"] = text });
        }
    }

    private static JsonArray BuildMessages(List<LlmChatMessage> messages, bool cacheConversation, int breakpointsLeft)
    {
        var conversation = messages.Where(m => m.Role != "system").ToList();
        var result = new JsonArray();
        var breakpointTargets = new List<JsonArray>();

        for (int i = 0; i < conversation.Count; i++)
        {
            var m = conversation[i];
            var content = BuildContent(m);
            result.Add(new JsonObject
            {
                ["role"] = m.Role == "assistant" ? "assistant" : "user",
                ["content"] = content
            });

            // The last message always closes a prefix: the next tool-loop request repeats everything up to it.
            if (cacheConversation && (m.CacheBreakpoint || i == conversation.Count - 1))
            {
                breakpointTargets.Add(content);
            }
        }

        foreach (var content in breakpointTargets.TakeLast(Math.Max(0, breakpointsLeft)))
        {
            if (content.Count > 0 && content[^1] is JsonObject lastBlock && IsCacheable(lastBlock))
            {
                lastBlock["cache_control"] = CacheControl();
            }
        }

        return result;
    }

    private static bool IsCacheable(JsonObject block) => block["type"]?.GetValue<string>() switch
    {
        "thinking" or "redacted_thinking" => false,
        "text" => !string.IsNullOrEmpty(block["text"]?.GetValue<string>()),
        _ => true
    };

    private static JsonArray BuildContent(LlmChatMessage m)
    {
        var blocks = new JsonArray();
        if (m.Role == "assistant" && m.ToolCalls is { Count: > 0 })
        {
            // Thinking blocks must come back unmodified and ahead of the content they preceded.
            AddThinkingBlocks(blocks, m.ToolCalls[0].ProviderExtraJson);
            AddText(blocks, m.Content);
            for (int i = 0; i < m.ToolCalls.Count; i++)
            {
                var call = m.ToolCalls[i];
                if (i > 0) AddThinkingBlocks(blocks, call.ProviderExtraJson);
                blocks.Add(new JsonObject
                {
                    ["type"] = "tool_use",
                    ["id"] = call.Id,
                    ["name"] = call.Name,
                    ["input"] = ParseToolInput(call.ArgumentsJson)
                });
            }
        }
        else if (m.Role == "tool")
        {
            blocks.Add(new JsonObject
            {
                ["type"] = "tool_result",
                ["tool_use_id"] = m.ToolCallId ?? string.Empty,
                ["content"] = m.Content
            });
        }
        else
        {
            blocks.Add(new JsonObject { ["type"] = "text", ["text"] = m.Content });
        }
        return blocks;
    }

    private static JsonObject ParseToolInput(string argumentsJson)
    {
        try
        {
            if (JsonNode.Parse(argumentsJson) is JsonObject obj) return obj;
        }
        catch (JsonException)
        {
            // Fall through: a call with unparsable arguments is replayed with an empty input.
        }
        return new JsonObject();
    }

    /// <summary>Replays the <c>thinking</c> / <c>redacted_thinking</c> blocks the stream parser attached to a tool call.</summary>
    private static void AddThinkingBlocks(JsonArray blocks, string? providerExtraJson)
    {
        if (string.IsNullOrWhiteSpace(providerExtraJson)) return;
        try
        {
            if (JsonNode.Parse(providerExtraJson) is not JsonArray stored) return;
            foreach (var node in stored)
            {
                if (node is JsonObject block &&
                    block["type"]?.GetValueKind() == JsonValueKind.String &&
                    block["type"]!.GetValue<string>() is "thinking" or "redacted_thinking")
                {
                    blocks.Add(block.DeepClone());
                }
            }
        }
        catch (JsonException)
        {
            // Not Anthropic thinking data (e.g. another provider's extra content): nothing to replay.
        }
    }
}
