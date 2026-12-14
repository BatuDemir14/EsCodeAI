using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class CodeSearchSymbolsTool : CodeIndexTool
{
    public CodeSearchSymbolsTool(ICodeIndexService index, IWorkspaceService workspaceService)
        : base(index, workspaceService)
    {
    }

    public override string Name => "code_search_symbols";

    public override string Description =>
        "Search the code index for symbols (classes, interfaces, functions, methods) whose name contains the query. " +
        "Returns path:line-range, kind and signature (max 50). Prefer this over search_code to find declarations.";

    public override object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            query = new { type = "string", description = "Part of a symbol name, e.g. 'ToolBroker'. Several words must all match." },
            root = new { type = "string", description = RootParameterDescription }
        },
        required = new[] { "query" }
    };

    public override Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var query = Argument(argumentsJson, "query", "q", "name", "symbol", "pattern");
        if (string.IsNullOrEmpty(query))
        {
            return Task.FromResult(new ToolExecutionResult(true, false, "Parameter error: 'query' is required."));
        }

        return Task.FromResult(QueryRoots(
            argumentsJson,
            context,
            (root, limit) => Index.SearchSymbols(root.Path, query, limit).Select(Format),
            $"No symbol matching '{query}' in the code index."));
    }
}
