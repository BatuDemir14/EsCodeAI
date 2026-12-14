using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Tools;

public sealed class CodeFileOutlineTool : CodeIndexTool
{
    public CodeFileOutlineTool(ICodeIndexService index, IWorkspaceService workspaceService)
        : base(index, workspaceService)
    {
    }

    public override string Name => "code_file_outline";

    public override string Description =>
        "List the symbols declared in one file, in source order, with line ranges and signatures (max 50). " +
        "Cheaper than reading the whole file.";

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
            (root, path) => Index.GetFileOutline(root.Path, path, MaxResults).Select(Format),
            path => $"No symbols recorded for '{path}' (not indexed, or it declares none)."));
}
