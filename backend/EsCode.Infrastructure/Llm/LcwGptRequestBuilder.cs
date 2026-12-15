using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// Builds the request of the LCW GPT gateway (<c>POST {root}/api/service/message</c>). The gateway takes one user
/// message plus a free-text system prompt, so the EsCode conversation is flattened: system messages and the
/// earlier turns go into <c>systemPrompt</c>, the latest user text into <c>message</c>.
/// </summary>
internal static class LcwGptRequestBuilder
{
    public const string MessagePath = "/api/service/message";
    public const string ModelsPath = "/api/service/models";

    /// <summary>Sent as <c>message</c> when the conversation does not end with a user turn (e.g. after a tool result).</summary>
    public const string ContinuationMessage =
        "Continue the task using the latest turn above (for example, the tool result). Reply to the user or call the next tool.";

    public const string HistoryHeading = "## Conversation history";
    public const string LatestTurnHeading = "## Latest turn";

    // Prompt text, not HTML: keep Turkish letters and quotes readable for the model.
    private static readonly JsonSerializerOptions PromptJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Host root of the gateway: trimmed, without a trailing '/' or a '/v1' suffix.</summary>
    public static string ResolveApiRoot(string? baseUrl)
    {
        var root = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            root = root[..^3].TrimEnd('/');
        }
        return root;
    }

    public static string BuildBody(LlmCompletionRequest request)
    {
        var (systemPrompt, message) = SplitPrompt(request.Messages);
        var payload = new Dictionary<string, object?>
        {
            ["message"] = message,
            ["modelKey"] = request.ModelId,
            ["systemPrompt"] = systemPrompt,
            ["temperature"] = request.Temperature
        };
        return JsonSerializer.Serialize(payload);
    }

    public static HttpRequestMessage Build(string endpoint, string body, string? apiKey)
    {
        var httpReq = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        httpReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }
        return httpReq;
    }

    /// <summary>
    /// Splits the conversation into the gateway's <c>systemPrompt</c> and <c>message</c>. A final non-empty user
    /// turn becomes <c>message</c> verbatim (multi-line text kept); otherwise the final turn is shown under
    /// "## Latest turn" and <c>message</c> asks the model to continue.
    /// </summary>
    public static (string SystemPrompt, string Message) SplitPrompt(IReadOnlyList<LlmChatMessage> messages)
    {
        var systemParts = new List<string>();
        var turns = new List<LlmChatMessage>();
        foreach (var m in messages)
        {
            if (m.Role == "system")
            {
                if (!string.IsNullOrWhiteSpace(m.Content)) systemParts.Add(m.Content.Trim());
            }
            else
            {
                turns.Add(m);
            }
        }

        string message;
        List<LlmChatMessage> history;
        LlmChatMessage? latest = null;
        if (turns.Count > 0 && turns[^1].Role == "user" && !string.IsNullOrWhiteSpace(turns[^1].Content))
        {
            message = turns[^1].Content;
            history = turns.GetRange(0, turns.Count - 1);
        }
        else
        {
            message = ContinuationMessage;
            history = turns.Count > 0 ? turns.GetRange(0, turns.Count - 1) : [];
            latest = turns.Count > 0 ? turns[^1] : null;
        }

        var prompt = new StringBuilder(string.Join("\n\n", systemParts));
        if (history.Count > 0)
        {
            AppendSection(prompt, HistoryHeading);
            prompt.Append(string.Join("\n\n", history.Select(FormatTurn)));
        }
        if (latest is not null)
        {
            AppendSection(prompt, LatestTurnHeading);
            prompt.Append(FormatTurn(latest));
        }

        return (prompt.ToString(), message);
    }

    private static void AppendSection(StringBuilder prompt, string heading)
    {
        if (prompt.Length > 0) prompt.Append("\n\n");
        prompt.Append(heading).Append('\n');
    }

    private static string FormatTurn(LlmChatMessage m)
    {
        if (m.Role == "tool")
        {
            return $"[tool:{(string.IsNullOrWhiteSpace(m.Name) ? "unknown" : m.Name)}]: {m.Content}";
        }

        var text = new StringBuilder();
        text.Append('[').Append(m.Role).Append("]: ").Append(m.Content);
        if (m.Role == "assistant" && m.ToolCalls is { Count: > 0 })
        {
            foreach (var call in m.ToolCalls)
            {
                text.Append('\n').Append("<tool_call>").Append(FormatToolCall(call)).Append("</tool_call>");
            }
        }
        return text.ToString();
    }

    /// <summary>Same shape the model is told to emit (see <see cref="XmlToolProtocol"/>).</summary>
    private static string FormatToolCall(LlmToolCall call)
    {
        JsonNode? arguments;
        try
        {
            arguments = string.IsNullOrWhiteSpace(call.ArgumentsJson) ? new JsonObject() : JsonNode.Parse(call.ArgumentsJson);
        }
        catch (JsonException)
        {
            arguments = JsonValue.Create(call.ArgumentsJson);
        }

        var node = new JsonObject
        {
            ["name"] = call.Name,
            ["arguments"] = arguments ?? new JsonObject()
        };
        return node.ToJsonString(PromptJson);
    }
}
