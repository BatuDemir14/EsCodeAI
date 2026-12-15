using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Translates the <c>data:</c> payloads of an Anthropic Messages stream into <see cref="LlmStreamChunk"/>s.
/// Thinking blocks (with their signature) are kept and attached to the next tool call so they can be sent back
/// unchanged with it. Usage is reported once by <see cref="Complete"/>: <c>PromptTokens</c> is the whole input,
/// i.e. <c>input_tokens + cache_read_input_tokens + cache_creation_input_tokens</c> (Anthropic's
/// <c>input_tokens</c> alone excludes the cached part).
/// </summary>
internal sealed class AnthropicStreamParser
{
    private readonly StringBuilder _toolArgs = new();
    private readonly StringBuilder _thinkingText = new();
    private readonly StringBuilder _thinkingSignature = new();
    private readonly JsonArray _pendingThinkingBlocks = new();
    private string? _blockType;
    private string? _toolId;
    private string? _toolName;
    private int? _inputTokens;
    private int? _outputTokens;
    private int? _cacheReadTokens;
    private int? _cacheCreationTokens;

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

            switch (root.TryGetProperty("type", out var tp) ? tp.GetString() : null)
            {
                case "message_start":
                    if (root.TryGetProperty("message", out var message) && message.TryGetProperty("usage", out var startUsage))
                    {
                        ReadUsage(startUsage);
                    }
                    break;
                case "message_delta":
                    if (root.TryGetProperty("usage", out var deltaUsage))
                    {
                        ReadUsage(deltaUsage);
                    }
                    // "max_tokens" is reported as OpenAI's "length", so callers check one value for a cut-off answer.
                    if (root.TryGetProperty("delta", out var stopDelta) && stopDelta.ValueKind == JsonValueKind.Object &&
                        stopDelta.TryGetProperty("stop_reason", out var stop) && stop.ValueKind == JsonValueKind.String)
                    {
                        var reason = stop.GetString();
                        chunks.Add(new LlmStreamChunk(FinishReason: reason == "max_tokens" ? LlmFinishReasons.Length : reason));
                    }
                    break;
                case "content_block_start":
                    if (root.TryGetProperty("content_block", out var block))
                    {
                        StartBlock(block);
                    }
                    break;
                case "content_block_delta":
                    if (root.TryGetProperty("delta", out var delta))
                    {
                        ReadDelta(delta, chunks);
                    }
                    break;
                case "content_block_stop":
                    StopBlock(chunks);
                    break;
            }
        }

        return chunks;
    }

    /// <summary>The usage chunk, once the stream has ended.</summary>
    public IEnumerable<LlmStreamChunk> Complete()
    {
        if (!_inputTokens.HasValue && !_outputTokens.HasValue) yield break;

        int cacheRead = _cacheReadTokens ?? 0;
        int cacheCreation = _cacheCreationTokens ?? 0;
        yield return new LlmStreamChunk(
            PromptTokens: (_inputTokens ?? 0) + cacheRead + cacheCreation,
            CompletionTokens: _outputTokens,
            CacheReadTokens: _cacheReadTokens,
            CacheCreationTokens: _cacheCreationTokens);
    }

    private void ReadUsage(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object) return;
        _inputTokens = ReadInt(usage, "input_tokens") ?? _inputTokens;
        _outputTokens = ReadInt(usage, "output_tokens") ?? _outputTokens;
        _cacheReadTokens = ReadInt(usage, "cache_read_input_tokens") ?? _cacheReadTokens;
        _cacheCreationTokens = ReadInt(usage, "cache_creation_input_tokens") ?? _cacheCreationTokens;
    }

    private static int? ReadInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    private void StartBlock(JsonElement block)
    {
        _blockType = block.TryGetProperty("type", out var type) ? type.GetString() : null;
        switch (_blockType)
        {
            case "tool_use":
                _toolId = block.TryGetProperty("id", out var id) ? id.GetString() : null;
                _toolName = block.TryGetProperty("name", out var name) ? name.GetString() : null;
                _toolArgs.Clear();
                break;
            case "thinking":
                _thinkingText.Clear();
                _thinkingSignature.Clear();
                if (block.TryGetProperty("thinking", out var text)) _thinkingText.Append(text.GetString());
                if (block.TryGetProperty("signature", out var signature)) _thinkingSignature.Append(signature.GetString());
                break;
            case "redacted_thinking":
                // Opaque and complete at block start; it has to be passed back exactly as received.
                _pendingThinkingBlocks.Add(JsonNode.Parse(block.GetRawText()));
                break;
        }
    }

    private void ReadDelta(JsonElement delta, List<LlmStreamChunk> chunks)
    {
        switch (delta.TryGetProperty("type", out var type) ? type.GetString() : null)
        {
            case "text_delta":
                if (delta.TryGetProperty("text", out var text))
                {
                    chunks.Add(new LlmStreamChunk(ContentDelta: text.GetString()));
                }
                break;
            case "thinking_delta":
                if (delta.TryGetProperty("thinking", out var thinking))
                {
                    _thinkingText.Append(thinking.GetString());
                    chunks.Add(new LlmStreamChunk(ReasoningDelta: thinking.GetString()));
                }
                break;
            case "signature_delta":
                if (delta.TryGetProperty("signature", out var signature))
                {
                    _thinkingSignature.Append(signature.GetString());
                }
                break;
            case "input_json_delta":
                if (delta.TryGetProperty("partial_json", out var partialJson))
                {
                    _toolArgs.Append(partialJson.GetString());
                }
                break;
        }
    }

    private void StopBlock(List<LlmStreamChunk> chunks)
    {
        if (_blockType == "thinking")
        {
            _pendingThinkingBlocks.Add(new JsonObject
            {
                ["type"] = "thinking",
                ["thinking"] = _thinkingText.ToString(),
                ["signature"] = _thinkingSignature.ToString()
            });
        }
        else if (_blockType == "tool_use" && !string.IsNullOrWhiteSpace(_toolName))
        {
            string? thinkingJson = _pendingThinkingBlocks.Count > 0 ? _pendingThinkingBlocks.ToJsonString() : null;
            _pendingThinkingBlocks.Clear();
            chunks.Add(new LlmStreamChunk(CompletedToolCall: new LlmToolCall(
                _toolId ?? Guid.NewGuid().ToString("N")[..12],
                _toolName!,
                _toolArgs.Length == 0 ? "{}" : _toolArgs.ToString(),
                thinkingJson)));
            _toolId = null;
            _toolName = null;
            _toolArgs.Clear();
        }

        _blockType = null;
    }
}
