using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex;

namespace EsCode.Infrastructure.Tools;

/// <summary>
/// The layered sub-graph around a concept or symbol, over every indexed root of the workspace. The model
/// reads a compact text; the same graph goes to the app as structured data for the interactive card.
/// </summary>
public sealed class CodeGraphTool : CodeIndexTool
{
    public const int DefaultNodes = 40;
    public const int MaxNodes = 80;

    private static readonly JsonSerializerOptions DisplayJson = new(JsonSerializerDefaults.Web);

    public CodeGraphTool(ICodeIndexService index, IWorkspaceService workspaceService)
        : base(index, workspaceService)
    {
    }

    public override string Name => "code_graph";

    public override string Description =>
        "Show what a concept, feature or symbol is connected to: the files that match it and the files they use or are used by, " +
        "grouped into architectural layers (UI, API, Application, Domain, Infrastructure, Tests) across all workspace roots. " +
        "Use it for questions like 'what is connected to X', 'which layers does X touch', 'show the layers of the payment system'. " +
        "The query is matched against symbol names and file paths as typed (no translation): pass the identifier or the word used " +
        "in the code, e.g. 'payment' or 'ToolBroker'; several words narrow the match. The user sees the result as an interactive graph card. " +
        $"Read-only; at most {MaxNodes} files.";

    public override object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            query = new { type = "string", description = "Concept, symbol or file name to start from, e.g. 'payment', 'ToolBroker', 'OrderService'." },
            depth = new { type = "integer", description = $"How many steps to follow edges from the matches (1-{CodeGraphQuery.MaxDepth}, default {CodeGraphQuery.DefaultDepth})." },
            max_nodes = new { type = "integer", description = $"Maximum number of files in the graph (default {DefaultNodes}, at most {MaxNodes})." },
            direction = new
            {
                type = "string",
                @enum = new[] { CodeGraphQuery.DirectionBoth, CodeGraphQuery.DirectionDependencies, CodeGraphQuery.DirectionDependents },
                description = "both (default), dependencies (what the matches use) or dependents (what uses the matches)."
            }
        },
        required = new[] { "query" }
    };

    public override Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var text = Argument(argumentsJson, "query", "q", "concept", "symbol", "name");
        if (string.IsNullOrEmpty(text))
        {
            return Task.FromResult(new ToolExecutionResult(true, false, "Parameter error: 'query' is required."));
        }

        var direction = Argument(argumentsJson, "direction") ?? CodeGraphQuery.DirectionBoth;
        var query = new CodeGraphQuery(
            text,
            NodeId: null,
            Depth: Integer(argumentsJson, CodeGraphQuery.DefaultDepth, "depth"),
            MaxNodes: Math.Clamp(Integer(argumentsJson, DefaultNodes, "max_nodes", "maxNodes", "limit"), 1, MaxNodes),
            Direction: direction);

        var graph = Index.QueryGraph(context.Workspace.Roots, query);
        var output = CodeGraphTextFormatter.Format(graph, labelRoots: context.Workspace.Roots.Count > 1);
        return Task.FromResult(new ToolExecutionResult(
            true,
            true,
            output,
            DisplayJson: graph.NodeCount > 0 ? JsonSerializer.Serialize(graph, DisplayJson) : null));
    }

    /// <summary>An integer argument given as a number or as digits in a string; the default otherwise.</summary>
    private static int Integer(string argumentsJson, int fallback, params string[] names)
    {
        try
        {
            var json = JsonElement.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
            if (json.ValueKind != JsonValueKind.Object) return fallback;
            foreach (var name in names)
            {
                if (!json.TryGetProperty(name, out var value)) continue;
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)) return number;
                if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out int parsed)) return parsed;
            }
        }
        catch (JsonException)
        {
            // Malformed arguments are rejected before a tool runs; fall back to the default all the same.
        }

        return fallback;
    }
}
