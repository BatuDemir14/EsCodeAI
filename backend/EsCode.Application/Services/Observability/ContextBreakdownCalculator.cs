using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Agent.Compaction;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Splits one model request into its parts (<see cref="ContextComponentKeys"/>) and measures each with the same
/// estimator the agent budgets with (6 tokens per message, 10 per tool call, as in
/// <c>ConversationHistoryBuilder.EstimateMessagesTokens</c>). Pure: it reads the request and keeps no text.
/// </summary>
public static class ContextBreakdownCalculator
{
    public const string CodeMapHeader = "## Code Index";
    private const int MessageOverheadTokens = 6;
    private const int ToolCallOverheadTokens = 10;
    private const int ToolDefinitionOverheadTokens = 10;

    private static readonly string[] Order =
    [
        ContextComponentKeys.SystemPrompt, ContextComponentKeys.ProjectRules, ContextComponentKeys.CodeMap,
        ContextComponentKeys.ToolDefinitions, ContextComponentKeys.Summary, ContextComponentKeys.History,
        ContextComponentKeys.SystemPerTurn, ContextComponentKeys.WorkspaceContext, ContextComponentKeys.CurrentMessage,
        ContextComponentKeys.TurnMessages, ContextComponentKeys.ToolResults
    ];

    private static readonly HashSet<string> CacheableKeys =
    [
        ContextComponentKeys.SystemPrompt, ContextComponentKeys.ProjectRules, ContextComponentKeys.CodeMap,
        ContextComponentKeys.ToolDefinitions, ContextComponentKeys.Summary, ContextComponentKeys.History
    ];

    private static readonly string[] ContextClosingTags =
        ["</workspace_context>", "</session_files_context>", "</parallel_subagents_report>"];

    /// <param name="initialMessageCount">Messages the turn started with; the last of them is the user's current message.</param>
    /// <param name="projectRulesSection">The project rule text inside the system prompt (empty when none).</param>
    /// <param name="toolDefinitions">Pre-measured tool definitions (see <see cref="MeasureTools"/>).</param>
    public static ContextBreakdown Calculate(
        IReadOnlyList<LlmChatMessage> messages,
        int initialMessageCount,
        string projectRulesSection,
        (int Tokens, string Hash) toolDefinitions,
        int contextLimitTokens,
        Func<string, int> estimate)
    {
        var tokens = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string key, int value)
        {
            if (value > 0) tokens[key] = tokens.GetValueOrDefault(key) + value;
        }

        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var history = new StringBuilder();
        int finalUserIndex = Math.Clamp(initialMessageCount, 1, messages.Count) - 1;

        for (int i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            var content = m.Content ?? string.Empty;
            int toolCallTokens = m.ToolCalls?.Sum(tc => ToolCallOverheadTokens + estimate(tc.ArgumentsJson)) ?? 0;

            if (i == 0 && m.Role == "system")
            {
                AddSystemPrompt(content, m.CacheablePrefixLength ?? content.Length, projectRulesSection, estimate, Add, hashes);
                Add(ContextComponentKeys.SystemPrompt, MessageOverheadTokens);
            }
            else if (i < finalUserIndex)
            {
                bool isSummary = PriorMessageFormatter.IsSummaryText(content) ||
                    (m.Role == "assistant" && content == PriorMessageFormatter.SummaryAcknowledgement);
                Add(isSummary ? ContextComponentKeys.Summary : ContextComponentKeys.History,
                    MessageOverheadTokens + estimate(content) + toolCallTokens);
                history.Append(m.Role).Append('\n').Append(content).Append('\n');
            }
            else if (i == finalUserIndex)
            {
                int split = WorkspaceContextEnd(content);
                Add(ContextComponentKeys.WorkspaceContext, split > 0 ? estimate(content[..split]) : 0);
                Add(ContextComponentKeys.CurrentMessage, MessageOverheadTokens + estimate(content[split..]) + toolCallTokens);
            }
            else
            {
                Add(m.Role == "tool" ? ContextComponentKeys.ToolResults : ContextComponentKeys.TurnMessages,
                    MessageOverheadTokens + estimate(content) + toolCallTokens);
            }
        }

        Add(ContextComponentKeys.ToolDefinitions, toolDefinitions.Tokens);
        if (toolDefinitions.Tokens > 0) hashes["tools"] = toolDefinitions.Hash;
        hashes["history"] = ShortHash(history.ToString());

        var components = Order
            .Where(tokens.ContainsKey)
            .Select(k => new ContextComponent(k, tokens[k], CacheableKeys.Contains(k)))
            .ToList();
        int total = components.Sum(c => c.Tokens);
        return new ContextBreakdown(components, total, total, null, contextLimitTokens, hashes);
    }

    /// <summary>Tokens and hash of the tool definitions; measured once per turn since the set does not change within it.</summary>
    public static (int Tokens, string Hash) MeasureTools(IReadOnlyList<LlmToolDefinition>? tools, Func<string, int> estimate)
    {
        if (tools is not { Count: > 0 }) return (0, string.Empty);
        var sb = new StringBuilder();
        int tokens = 0;
        foreach (var tool in tools)
        {
            var text = $"{tool.Name}\n{tool.Description}\n{JsonSerializer.Serialize(tool.ParametersSchema)}";
            tokens += ToolDefinitionOverheadTokens + estimate(text);
            sb.Append(text).Append('\n');
        }
        return (tokens, ShortHash(sb.ToString()));
    }

    /// <summary>
    /// Scales the parts so they add up to what the provider reported, keeping their proportions (largest remainder,
    /// so the sum is exact). Without a report the breakdown is returned unchanged.
    /// </summary>
    public static ContextBreakdown ScaleTo(ContextBreakdown breakdown, int? reportedTokens)
    {
        if (reportedTokens is not > 0 || breakdown.TotalTokens <= 0)
        {
            return breakdown;
        }

        int target = reportedTokens.Value;
        double factor = (double)target / breakdown.TotalTokens;
        var raw = breakdown.Components.Select(c => c.Tokens * factor).ToList();
        var floors = raw.Select(r => (int)Math.Floor(r)).ToList();
        int remainder = target - floors.Sum();
        foreach (var idx in raw.Select((r, i) => (Frac: r - Math.Floor(r), i)).OrderByDescending(x => x.Frac).Take(Math.Max(0, remainder)).Select(x => x.i))
        {
            floors[idx]++;
        }

        var scaled = breakdown.Components.Select((c, i) => c with { Tokens = floors[i] }).ToList();
        return breakdown with { Components = scaled, TotalTokens = scaled.Sum(c => c.Tokens), ReportedTokens = target };
    }

    public static string ShortHash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];

    private static void AddSystemPrompt(
        string content,
        int stableLength,
        string projectRulesSection,
        Func<string, int> estimate,
        Action<string, int> add,
        Dictionary<string, string> hashes)
    {
        stableLength = Math.Clamp(stableLength, 0, content.Length);
        var stable = content[..stableLength];
        var perTurn = content[stableLength..];
        hashes["system_stable"] = ShortHash(stable);
        if (perTurn.Length > 0) hashes["system_per_turn"] = ShortHash(perTurn);

        var rest = stable;
        if (projectRulesSection.Length > 0 && rest.IndexOf(projectRulesSection, StringComparison.Ordinal) is var rulesAt and >= 0)
        {
            add(ContextComponentKeys.ProjectRules, estimate(projectRulesSection));
            rest = string.Concat(rest.AsSpan(0, rulesAt), rest.AsSpan(rulesAt + projectRulesSection.Length));
        }

        int mapAt = rest.IndexOf(CodeMapHeader, StringComparison.Ordinal);
        if (mapAt >= 0)
        {
            int webAt = rest.IndexOf(WebContentPromptSection.Text, mapAt, StringComparison.Ordinal);
            int mapEnd = webAt >= 0 ? webAt : rest.Length;
            add(ContextComponentKeys.CodeMap, estimate(rest[mapAt..mapEnd]));
            rest = string.Concat(rest.AsSpan(0, mapAt), rest.AsSpan(mapEnd));
        }

        add(ContextComponentKeys.SystemPrompt, estimate(rest));
        add(ContextComponentKeys.SystemPerTurn, estimate(perTurn));
    }

    /// <summary>Where the context blocks in front of the user's own text end (0 when there are none).</summary>
    private static int WorkspaceContextEnd(string content)
    {
        int end = 0;
        foreach (var tag in ContextClosingTags)
        {
            int at = content.LastIndexOf(tag, StringComparison.Ordinal);
            if (at >= 0) end = Math.Max(end, at + tag.Length);
        }
        return end;
    }
}
