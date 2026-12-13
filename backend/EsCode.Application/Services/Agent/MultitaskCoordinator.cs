using System.Text;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Multitask mode: decides whether a request is broad enough for parallel read-only sub-agents and runs
/// them, returning their briefs to the main agent.
/// </summary>
public sealed class MultitaskCoordinator
{
    /// <summary>Internal event type carrying the combined sub-agent briefs; never forwarded to the client.</summary>
    public const string InternalSummaryEventType = "multitask_internal_summary";

    private readonly IModePolicyService _modePolicyService;
    private readonly IMultiAgentManager _multiAgentManager;
    private readonly ILlmClientFactory _llmClientFactory;
    private readonly IToolBroker _toolBroker;
    private readonly IContextEngine _contextEngine;

    public MultitaskCoordinator(
        IModePolicyService modePolicyService,
        IMultiAgentManager multiAgentManager,
        ILlmClientFactory llmClientFactory,
        IToolBroker toolBroker,
        IContextEngine contextEngine)
    {
        _modePolicyService = modePolicyService;
        _multiAgentManager = multiAgentManager;
        _llmClientFactory = llmClientFactory;
        _toolBroker = toolBroker;
        _contextEngine = contextEngine;
    }

    public static bool ShouldSpawnSubAgents(string userPrompt, string workspace)
    {
        if (string.IsNullOrWhiteSpace(workspace) || !Directory.Exists(workspace))
            return false;

        bool hasNonTrivialWorkspace =
            Directory.EnumerateFiles(workspace, "*", SearchOption.TopDirectoryOnly).Count() >= 2 ||
            Directory.EnumerateDirectories(workspace).Any(d => !Path.GetFileName(d).StartsWith('.'));
        if (!hasNonTrivialWorkspace) return false;

        var clean = (userPrompt ?? string.Empty).Trim();
        if (clean.Length < 20) return false;

        int score = 0;

        string[] archKeywords =
        {
            "backend", "frontend", "api", "database", "sqlite", "test", "unit test", "refactor",
            "mimari", "katman", "servis", "controller", "security", "güvenlik", "auth", "entegre", "migration"
        };
        int matchedScopes = archKeywords.Count(k => clean.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (matchedScopes >= 3) score += 3;
        else if (matchedScopes >= 2) score += 2;
        else if (matchedScopes == 1) score += 1;

        if (Regex.IsMatch(clean, @"(\b1\.|\b2\.|\n-\s|\n\*\s)"))
            score += 2;
        if (Regex.IsMatch(clean, @"\b(and also|hem\b.*\bhem|ayrıca|ve aynı zamanda|birlikte|parallel)\b", RegexOptions.IgnoreCase) ||
            clean.Count(c => c == ',') >= 2)
            score += 1;

        int fileMentions = Regex.Count(clean, @"(@\w+|\.\b(cs|ts|tsx|js|py|sql|json)\b)", RegexOptions.IgnoreCase);
        if (fileMentions >= 2) score += 2;

        return score >= 3;
    }

    public async IAsyncEnumerable<AgentStreamEvent> RunAsync(
        AgentJob parentJob,
        string userPrompt,
        string workspace,
        LlmProviderConfig provider,
        string apiKey,
        string modelId,
        AppSettings settings,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var readMode = await _modePolicyService.GetModeAsync("plan", ct);
        var subSpecs = new[]
        {
            (Name: "Research Sub-Agent", Role: "Architecture & Codebase Explorer",
             Prompt: $"Inspect key workspace files relevant to this task (at most 2 tool calls total) and summarize architecture & constraints concisely:\n{userPrompt}"),
            (Name: "Design & Edge-Case Sub-Agent", Role: "SOLID Design & Test Strategist",
             Prompt: $"Outline a concise SOLID design, edge-case checklist, and verification plan for this task:\n{userPrompt}")
        };

        var subJobs = subSpecs
            .Take(Math.Clamp(settings.MaxParallelSubAgents, 1, 4))
            .Select(spec => _multiAgentManager.CreateJob(
                spec.Name, spec.Role, spec.Prompt, readMode.Id, modelId, parentJob.SessionId, parentJob.Id))
            .ToList();

        foreach (var sj in subJobs)
        {
            yield return new AgentStreamEvent("subagent", SubAgent: sj);
        }

        var llmClient = _llmClientFactory.CreateClient(provider.Kind);
        var readTools = _toolBroker.GetPermittedTools(readMode, settings).ToList();

        var tasks = subJobs.Select(async job =>
        {
            try
            {
                var msgs = new List<LlmChatMessage>
                {
                    new("system", "You are a fast parallel sub-agent in EsCode Multitask mode. Use at most 2 read tool calls total, then return a concise bullet brief."),
                    new("user", $"Workspace: {workspace}\nTask:\n{job.TaskPrompt}")
                };

                const int hardToolCallCap = 2;
                int executedCount = 0;
                var sb = new StringBuilder();

                for (int step = 0; step < 3; step++)
                {
                    var calls = new List<LlmToolCall>();
                    bool allowMoreTools = executedCount < hardToolCallCap;
                    var req = new LlmCompletionRequest(
                        provider, apiKey, modelId, msgs, allowMoreTools ? readTools : null, 0.2, 1200);

                    await foreach (var ch in llmClient.StreamChatAsync(req, ct))
                    {
                        if (!string.IsNullOrEmpty(ch.ContentDelta)) sb.Append(ch.ContentDelta);
                        if (ch.CompletedToolCall is not null) calls.Add(ch.CompletedToolCall);
                    }

                    if (!allowMoreTools || calls.Count == 0) break;

                    var permittedCalls = calls.Take(hardToolCallCap - executedCount).ToList();
                    msgs.Add(new LlmChatMessage("assistant", sb.ToString(), ToolCalls: permittedCalls));

                    var recs = await Task.WhenAll(permittedCalls.Select(c =>
                        _toolBroker.ExecuteToolAsync(c, new ToolExecutionContext(workspace, readMode, settings, parentJob.SessionId), ct)));

                    for (int i = 0; i < permittedCalls.Count; i++)
                    {
                        executedCount++;
                        var c = permittedCalls[i];
                        var rec = recs[i];
                        _multiAgentManager.UpdateJob(job.Id, j => j.Logs.Add($"Tool {c.Name} ({rec.DurationMs}ms)"));
                        msgs.Add(new LlmChatMessage("tool", _contextEngine.TruncateToTokenBudget(rec.ResultContent, 1500), ToolCallId: c.Id, Name: c.Name));
                    }
                    sb.Clear();
                }

                var summary = sb.ToString();
                _multiAgentManager.UpdateJob(job.Id, j =>
                {
                    j.Status = AgentTaskStatus.Completed;
                    j.CompletedAtUtc = DateTime.UtcNow;
                    j.ResultSummary = summary;
                });
                return $"### {job.Name} ({job.Role})\n{summary}";
            }
            catch (Exception ex)
            {
                // The job summary is shown in the agents panel: keep raw provider JSON out of it.
                var userMessage = ex is LlmApiException ? LlmErrorPresenter.FromException(ex).UserMessage : ex.Message;
                _multiAgentManager.UpdateJob(job.Id, j =>
                {
                    j.Status = AgentTaskStatus.Failed;
                    j.CompletedAtUtc = DateTime.UtcNow;
                    j.ResultSummary = userMessage;
                });
                return $"### {job.Name}\nSub-agent warning: {ex.Message}";
            }
        }).ToList();

        var results = await Task.WhenAll(tasks);
        foreach (var sj in subJobs)
        {
            yield return new AgentStreamEvent("subagent", SubAgent: sj);
        }

        yield return new AgentStreamEvent(
            InternalSummaryEventType,
            Text: string.Join("\n\n", results));
    }
}
