using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Benchmarks.Definitions;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// The model of scripted mode: replays the steps of a <see cref="ScriptedScenario"/>, one step per model
/// request. It makes the real agent loop run end to end without a provider, so the runner itself can be
/// verified. It says nothing about the quality of any model.
/// </summary>
public sealed class ScriptedLlmClient : ILlmClient
{
    private const int CharsPerToken = 4;

    private readonly IReadOnlyList<ScriptedStep> _steps;
    private readonly string _scriptedDirectory;
    private readonly IReadOnlyDictionary<string, string> _placeholders;
    private readonly List<string> _requestTexts = new();
    private int _calls;

    /// <param name="placeholders">Values for <c>{{name}}</c> in argument strings, e.g. <c>python</c> → <c>python3</c>.</param>
    public ScriptedLlmClient(ScriptedScenario scenario, string scriptedDirectory, IReadOnlyDictionary<string, string> placeholders)
    {
        _steps = scenario.Steps;
        _scriptedDirectory = scriptedDirectory;
        _placeholders = placeholders;
    }

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    /// <summary>Everything the agent sent to the model (all message contents per request), for leak checks.</summary>
    public IReadOnlyList<string> RequestTexts
    {
        get { lock (_requestTexts) { return _requestTexts.ToList(); } }
    }

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        ct.ThrowIfCancellationRequested();

        int call = Interlocked.Increment(ref _calls);
        var requestText = string.Join("\n", request.Messages.Select(m => m.Content));
        lock (_requestTexts)
        {
            _requestTexts.Add(requestText);
        }
        int promptTokens = Math.Max(1, requestText.Length / CharsPerToken);

        var step = StepFor(call);
        if (step is null || step.ToolCalls.Count == 0)
        {
            var text = step?.Text ?? "Done.";
            yield return new LlmStreamChunk(
                ContentDelta: text,
                PromptTokens: promptTokens,
                CompletionTokens: Math.Max(1, text.Length / CharsPerToken),
                FinishReason: "stop");
            yield break;
        }

        int completionChars = 0;
        var calls = new List<LlmToolCall>();
        for (int i = 0; i < step.ToolCalls.Count; i++)
        {
            var arguments = ResolveArguments(step.ToolCalls[i].Args, call);
            completionChars += arguments.Length;
            calls.Add(new LlmToolCall($"scripted-{call}-{i + 1}", step.ToolCalls[i].Tool, arguments));
        }

        for (int i = 0; i < calls.Count; i++)
        {
            bool last = i == calls.Count - 1;
            yield return new LlmStreamChunk(
                CompletedToolCall: calls[i],
                PromptTokens: last ? promptTokens : null,
                CompletionTokens: last ? Math.Max(1, completionChars / CharsPerToken) : null,
                FinishReason: last ? "tool_calls" : null);
        }
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(
        LlmProviderConfig provider,
        string apiKey,
        string? modelId,
        CancellationToken ct = default) =>
        Task.FromResult((true, "scripted", 0L));

    private ScriptedStep? StepFor(int call)
    {
        if (call <= _steps.Count)
        {
            return _steps[call - 1];
        }

        return _steps.Count > 0 && _steps[^1].RepeatForever ? _steps[^1] : null;
    }

    private string ResolveArguments(JsonElement args, int call)
    {
        if (args.ValueKind != JsonValueKind.Object)
        {
            return "{}";
        }

        var node = JsonNode.Parse(args.GetRawText())!;
        return Resolve(node, call)!.ToJsonString();
    }

    private JsonNode? Resolve(JsonNode? node, int call)
    {
        switch (node)
        {
            case JsonObject obj when obj.Count == 1 && obj.TryGetPropertyValue("$file", out var file) && file is JsonValue:
                return JsonValue.Create(ReadScriptFile(file.GetValue<string>()));
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (name, value) in obj)
                {
                    copy[name] = Resolve(value, call);
                }
                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var item in array)
                {
                    items.Add(Resolve(item, call));
                }
                return items;
            case JsonValue value when value.TryGetValue<string>(out var text):
                return JsonValue.Create(ReplacePlaceholders(text, call));
            default:
                return node?.DeepClone();
        }
    }

    private string ReplacePlaceholders(string text, int call)
    {
        if (!text.Contains("{{", StringComparison.Ordinal))
        {
            return text;
        }

        text = text.Replace("{{n}}", call.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        foreach (var (name, value) in _placeholders)
        {
            text = text.Replace("{{" + name + "}}", value, StringComparison.Ordinal);
        }
        return text;
    }

    private string ReadScriptFile(string relativePath)
    {
        var root = Path.GetFullPath(_scriptedDirectory);
        var full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsolationGuard.IsInside(full, root))
        {
            throw new BenchmarkUsageException($"Scripted file '{relativePath}' is outside the task's scripted folder.");
        }
        return File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
