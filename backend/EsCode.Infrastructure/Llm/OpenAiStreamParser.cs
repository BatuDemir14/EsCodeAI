using System.Text;
using System.Text.Json;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Translates the <c>data:</c> payloads of an OpenAI-compatible completion stream into <see cref="LlmStreamChunk"/>s.
/// Tool-call fragments are accumulated per index and emitted by <see cref="Complete"/>.
/// </summary>
internal sealed class OpenAiStreamParser
{
    private readonly SortedDictionary<int, ToolCallAccumulator> _toolCalls = new();
    private int? _promptTokens;
    private int? _completionTokens;
    private int? _cachedPromptTokens;
    private string? _finishReason;

    private sealed class ToolCallAccumulator
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public StringBuilder Arguments { get; } = new();
        public string? ExtraContentJson { get; set; }
    }

    /// <summary>Parses one JSON payload (the text after <c>data:</c>). Malformed payloads are skipped.</summary>
    public List<LlmStreamChunk> ParseData(string data)
    {
        var chunks = new List<LlmStreamChunk>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(data);
        }
        catch (JsonException)
        {
            return chunks;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return chunks;

            if (root.TryGetProperty("usage", out var usageElem) && usageElem.ValueKind == JsonValueKind.Object)
            {
                if (usageElem.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var ptv))
                    _promptTokens = ptv;
                if (usageElem.TryGetProperty("completion_tokens", out var cpt) && cpt.TryGetInt32(out var cptv))
                    _completionTokens = cptv;
                // prompt_tokens_details.cached_tokens: the part of prompt_tokens served from the provider's cache.
                if (usageElem.TryGetProperty("prompt_tokens_details", out var details) &&
                    details.ValueKind == JsonValueKind.Object &&
                    details.TryGetProperty("cached_tokens", out var cached) &&
                    cached.ValueKind == JsonValueKind.Number &&
                    cached.TryGetInt32(out var cachedValue))
                {
                    _cachedPromptTokens = cachedValue;
                }
            }

            if (!root.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array ||
                choices.GetArrayLength() == 0)
            {
                return chunks;
            }

            var choice = choices[0];
            if (choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String &&
                finish.GetString() is { Length: > 0 } reason)
            {
                // Added after the delta of the same payload, so the text arrives before the reason it ended.
                _finishReason = reason;
            }
            if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
            {
                AddText(delta, chunks);
                if (delta.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var tc in tcs.EnumerateArray())
                    {
                        AccumulateStreamedToolCall(tc);
                    }
                }
            }
            else if (choice.TryGetProperty("message", out var fullMsg) && fullMsg.ValueKind == JsonValueKind.Object)
            {
                // Handle non-streaming fallback responses transparently
                AddText(fullMsg, chunks);
                if (fullMsg.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                {
                    int idx = 0;
                    foreach (var tc in tcs.EnumerateArray())
                    {
                        AddCompleteToolCall(idx++, tc);
                    }
                }
            }
        }

        return chunks;
    }

    /// <summary>Call once after the stream ended: the accumulated tool calls, then the usage chunk if reported.</summary>
    public List<LlmStreamChunk> Complete()
    {
        var chunks = new List<LlmStreamChunk>();
        foreach (var acc in _toolCalls.Values)
        {
            if (string.IsNullOrWhiteSpace(acc.Name)) continue;
            var callId = string.IsNullOrWhiteSpace(acc.Id) ? Guid.NewGuid().ToString("N")[..12] : acc.Id;
            var argsJson = acc.Arguments.Length == 0 ? "{}" : acc.Arguments.ToString();
            chunks.Add(new LlmStreamChunk(CompletedToolCall: new LlmToolCall(callId, acc.Name, argsJson, acc.ExtraContentJson)));
        }

        if (_finishReason is not null)
        {
            chunks.Add(new LlmStreamChunk(FinishReason: _finishReason));
        }

        if (_promptTokens.HasValue || _completionTokens.HasValue)
        {
            chunks.Add(new LlmStreamChunk(
                PromptTokens: _promptTokens,
                CompletionTokens: _completionTokens,
                CacheReadTokens: _cachedPromptTokens));
        }
        return chunks;
    }

    private static void AddText(JsonElement message, List<LlmStreamChunk> chunks)
    {
        if (message.TryGetProperty("reasoning_content", out var rc) && rc.ValueKind == JsonValueKind.String)
        {
            var reasoning = rc.GetString();
            if (!string.IsNullOrEmpty(reasoning)) chunks.Add(new LlmStreamChunk(ReasoningDelta: reasoning));
        }

        if (message.TryGetProperty("content", out var cc) && cc.ValueKind == JsonValueKind.String)
        {
            var content = cc.GetString();
            if (!string.IsNullOrEmpty(content)) chunks.Add(new LlmStreamChunk(ContentDelta: content));
        }
    }

    private void AccumulateStreamedToolCall(JsonElement tc)
    {
        var acc = ResolveAccumulator(tc);
        CaptureExtraContent(tc, acc);

        if (tc.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
        {
            var idStr = idProp.GetString();
            if (!string.IsNullOrEmpty(idStr)) acc.Id = idStr;
        }

        if (tc.TryGetProperty("function", out var fnProp) && fnProp.ValueKind == JsonValueKind.Object)
        {
            if (fnProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            {
                var nStr = nameProp.GetString();
                if (!string.IsNullOrEmpty(nStr)) acc.Name += nStr;
            }
            if (fnProp.TryGetProperty("arguments", out var argProp) && argProp.ValueKind == JsonValueKind.String)
            {
                var aStr = argProp.GetString();
                if (!string.IsNullOrEmpty(aStr)) acc.Arguments.Append(aStr);
            }
        }
    }

    private void AddCompleteToolCall(int index, JsonElement tc)
    {
        var id = tc.TryGetProperty("id", out var idp) ? idp.GetString() ?? Guid.NewGuid().ToString("N")[..10] : Guid.NewGuid().ToString("N")[..10];
        var fn = tc.GetProperty("function");
        var name = fn.GetProperty("name").GetString() ?? string.Empty;
        var args = fn.TryGetProperty("arguments", out var ap) ? ap.GetString() ?? "{}" : "{}";
        var acc = new ToolCallAccumulator { Id = id, Name = name };
        acc.Arguments.Append(args);
        CaptureExtraContent(tc, acc);
        _toolCalls[index] = acc;
    }

    /// <summary>
    /// OpenAI streams tool-call fragments keyed by <c>index</c>. Some compatible endpoints (Gemini) omit it and
    /// send each call whole; there a fragment that starts a new call (new id, or a name when the last call
    /// already has one) opens a new slot instead of being glued onto the previous call.
    /// </summary>
    private ToolCallAccumulator ResolveAccumulator(JsonElement tc)
    {
        if (tc.TryGetProperty("index", out var idxProp) && idxProp.TryGetInt32(out var index))
        {
            if (!_toolCalls.TryGetValue(index, out var indexed))
            {
                indexed = new ToolCallAccumulator();
                _toolCalls[index] = indexed;
            }
            return indexed;
        }

        if (_toolCalls.Count > 0)
        {
            var last = _toolCalls[_toolCalls.Keys.Max()];
            if (!StartsNewCall(tc, last)) return last;
        }

        var created = new ToolCallAccumulator();
        _toolCalls[_toolCalls.Count == 0 ? 0 : _toolCalls.Keys.Max() + 1] = created;
        return created;
    }

    private static bool StartsNewCall(JsonElement tc, ToolCallAccumulator last)
    {
        if (tc.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
        {
            var id = idProp.GetString();
            if (!string.IsNullOrEmpty(id) && last.Id.Length > 0 && id != last.Id) return true;
        }

        return last.Name.Length > 0 &&
               tc.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object &&
               fn.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String &&
               !string.IsNullOrEmpty(name.GetString());
    }

    private static void CaptureExtraContent(JsonElement tc, ToolCallAccumulator acc)
    {
        if (tc.TryGetProperty("extra_content", out var extra) && extra.ValueKind == JsonValueKind.Object)
        {
            acc.ExtraContentJson = extra.GetRawText();
        }
    }
}
