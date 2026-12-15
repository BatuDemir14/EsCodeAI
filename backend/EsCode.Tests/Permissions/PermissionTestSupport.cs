using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Permissions;

/// <summary>Shared pieces of the permission-mode tests (issue #55).</summary>
internal static class PermissionTestSupport
{
    public const string EvaluatorModel = "evaluator-model";

    public static string Verdict(string verdict, string reason = "scripted") =>
        $$"""{"verdict": "{{verdict}}", "reason": "{{reason}}"}""";

    public static ToolExecutionContext Context(
        string mode,
        string userRequest = "Add isEmpty to src/cart.js and run the tests",
        IReadOnlyList<string>? untrusted = null,
        IReadOnlyList<string>? written = null,
        string? workspace = null,
        AppSettings? settings = null) => new(
        Workspace.SingleRoot(workspace ?? Path.GetTempPath()),
        new ModeProfile { Id = "agent", Name = "Agent", Permissions = ToolPermissionFlags.All },
        settings ?? new AppSettings { PermissionEvaluatorModelId = EvaluatorModel },
        "perm-session",
        "perm-turn",
        new PermissionScope(mode, userRequest, autoAcceptEdits: true, () => untrusted ?? [], () => written ?? []));
}

/// <summary>An evaluator with scripted answers; records every check it was given.</summary>
internal sealed class ScriptedEvaluator(params PermissionEvaluation[] answers) : IPermissionEvaluator
{
    private int _next;

    public List<PermissionCheck> Checks { get; } = [];

    public Task<PermissionEvaluation> EvaluateAsync(PermissionCheck check, AppSettings settings, CancellationToken ct = default)
    {
        lock (Checks) Checks.Add(check);
        var answer = answers.Length == 0 ? PermissionEvaluation.Unavailable("none") : answers[Math.Min(_next++, answers.Length - 1)];
        return Task.FromResult(answer);
    }
}

/// <summary>
/// A model whose answers depend on the requested model id: the evaluator model gets <paramref name="evaluator"/>,
/// every other request goes to the agent's scripted model. Lets one test host exercise the real evaluator.
/// </summary>
internal sealed class RoutingLlm(ILlmClient agent, Func<LlmCompletionRequest, IReadOnlyList<LlmStreamChunk>> evaluator) : ILlmClient
{
    public List<LlmCompletionRequest> EvaluatorRequests { get; } = [];

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        if (request.ModelId != PermissionTestSupport.EvaluatorModel)
        {
            await foreach (var chunk in agent.StreamChatAsync(request, ct)) yield return chunk;
            yield break;
        }

        lock (EvaluatorRequests) EvaluatorRequests.Add(request);
        await Task.Yield();
        foreach (var chunk in evaluator(request)) yield return chunk;
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "Mock OK", 1L));
}

/// <summary>A model for the evaluator alone: answers from a function, may wait first or throw.</summary>
internal sealed class EvaluatorLlm(Func<int, string> answer, TimeSpan? delay = null, Exception? failure = null) : ILlmClient
{
    private int _calls;

    public List<LlmCompletionRequest> Requests { get; } = [];

    public LlmProviderKind SupportedKind => LlmProviderKind.OpenAiCompatible;

    public async IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(
        LlmCompletionRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        lock (Requests) Requests.Add(request);
        var index = Interlocked.Increment(ref _calls) - 1;
        if (delay is { } wait) await Task.Delay(wait, ct);
        if (failure is not null) throw failure;
        yield return new LlmStreamChunk(ContentDelta: answer(index), PromptTokens: 80, CompletionTokens: 12);
    }

    public Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(new List<LlmModelInfo>());

    public Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default) =>
        Task.FromResult((true, "Mock OK", 1L));
}

internal sealed class FixedResolver : IProviderModelResolver
{
    public Task<(LlmProviderConfig Provider, string ApiKey, string ModelId)> ResolveAsync(
        string? providerId, string? modelId, AppSettings settings, CancellationToken ct = default) =>
        Task.FromResult((new LlmProviderConfig { Id = providerId ?? "local-lmstudio", Kind = LlmProviderKind.OpenAiCompatible }, "FAKE-KEY-NOT-REAL", modelId ?? "none"));
}

internal sealed class FixedClientFactory(ILlmClient client) : ILlmClientFactory
{
    public ILlmClient CreateClient(LlmProviderKind kind) => client;
}
