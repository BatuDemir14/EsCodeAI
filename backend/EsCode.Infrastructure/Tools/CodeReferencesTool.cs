using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class CodeReferencesTool : CodeIndexTool
{
    public CodeReferencesTool(ICodeIndexService index, IWorkspaceService workspaceService)
        : base(index, workspaceService)
    {
    }

    public override string Name => "code_references";

    public override string Description =>
        "Find where a symbol is used: calls, type references (parameters, fields, generics, JSX), inheritance and " +
        "implementations. Matching is by name, so same-named symbols are reported together. Returns path:line and the " +
        "enclosing symbol (max 50).";

    public override object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            symbol = new { type = "string", description = "Exact symbol name, e.g. 'IToolBroker' or 'ExecuteToolAsync'." },
            root = new { type = "string", description = RootParameterDescription }
        },
        required = new[] { "symbol" }
    };

    public override Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var symbol = Argument(argumentsJson, "symbol", "name", "query");
        if (string.IsNullOrEmpty(symbol))
        {
            return Task.FromResult(new ToolExecutionResult(true, false, "Parameter error: 'symbol' is required."));
        }

        return Task.FromResult(QueryRoots(
            argumentsJson,
            context,
            (root, limit) => Index.FindReferences(root.Path, symbol, limit).Select(Format),
            $"No usage of '{symbol}' in the code index."));
    }
}
