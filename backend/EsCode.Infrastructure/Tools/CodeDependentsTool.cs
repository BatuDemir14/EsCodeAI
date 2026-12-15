using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class CodeDependentsTool : CodeIndexTool
{
    public CodeDependentsTool(ICodeIndexService index, IWorkspaceService workspaceService)
        : base(index, workspaceService)
    {
    }

    public override string Name => "code_dependents";

    public override string Description =>
        "List the files that depend on a file: they import it or use a top-level symbol it declares. " +
        "One line per depending file with the first place it does so (max 50). Use it before changing a file's public surface.";

    public override object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "File path: 'src/a.ts', or 'rootName:src/a.ts' when the workspace has several roots." }
        },
        required = new[] { "path" }
    };

    public override Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default) =>
        Task.FromResult(QueryFile(
            argumentsJson,
            context,
            (root, path) => Index.GetDependents(root.Path, path, MaxResults).Select(Format),
            path => $"No file in the code index depends on '{path}'."));
}
