using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class CodeDefinitionTool : CodeIndexTool
{
    public CodeDefinitionTool(ICodeIndexService index, IWorkspaceService workspaceService)
        : base(index, workspaceService)
    {
    }

    public override string Name => "code_definition";

    public override string Description =>
        "Find where a symbol is declared, by exact name ('Greeter') or qualified name ('Greeter.Greet'). " +
        "Returns path:line-range, kind and signature (max 50).";

    public override object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            symbol = new { type = "string", description = "Exact symbol name, optionally qualified with its type: 'Type.Member'." },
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
            (root, limit) => Index.FindDefinitions(root.Path, symbol, limit).Select(Format),
            $"No declaration of '{symbol}' in the code index. Try code_search_symbols for a partial name."));
    }
}
