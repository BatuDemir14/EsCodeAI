using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

/// <summary>
/// Base of the read-only <c>code_*</c> tools. They need the same permission as <c>search_code</c>, so they
/// are available in every mode that can search. With several workspace roots each root has its own index:
/// results are prefixed <c>rootName:</c> and an optional <c>root</c> argument narrows the query.
/// </summary>
public abstract class CodeIndexTool : IToolHandler
{
    public const int MaxResults = 50;

    protected const string RootParameterDescription =
        "Optional name of the workspace root (project) to query. Without it every indexed root is queried.";

    private const string NoIndexMessage =
        "No code index exists for this workspace yet (the user can build one with 'Index project' in the app). " +
        "Use search_code and read_file instead.";

    protected CodeIndexTool(ICodeIndexService index, IWorkspaceService workspaceService)
    {
        Index = index;
        WorkspaceService = workspaceService;
    }

    protected ICodeIndexService Index { get; }

    protected IWorkspaceService WorkspaceService { get; }

    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract object ParametersSchema { get; }

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.SearchCode;

    public abstract Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default);

    protected static string? Argument(string argumentsJson, params string[] names) =>
        ListDirectoryTool.ExtractStringAny(argumentsJson, names)?.Trim();

    /// <summary>Runs a query over the indexed roots the call is about and joins the lines, at most <see cref="MaxResults"/>.</summary>
    protected ToolExecutionResult QueryRoots(
        string argumentsJson,
        ToolExecutionContext context,
        Func<WorkspaceRoot, int, IEnumerable<string>> linesOfRoot,
        string nothingFound)
    {
        IReadOnlyList<WorkspaceRoot> roots = context.Workspace.Roots;
        var rootName = GitToolRoots.RequestedRootName(argumentsJson);
        if (rootName is not null)
        {
            if (!GitToolRoots.TryFind(context, rootName, out var root, out var error))
            {
                return new ToolExecutionResult(true, false, error);
            }

            roots = [root];
        }

        var indexed = roots.Where(r => Index.HasIndex(r.Path)).ToList();
        if (indexed.Count == 0) return new ToolExecutionResult(true, true, NoIndexMessage);

        bool multiRoot = context.Workspace.Roots.Count > 1;
        var lines = new List<string>();
        foreach (var root in indexed)
        {
            int remaining = MaxResults - lines.Count;
            if (remaining <= 0) break;
            lines.AddRange(linesOfRoot(root, remaining).Take(remaining).Select(line => multiRoot ? $"{root.Name}:{line}" : line));
        }

        return Finish(indexed, lines, nothingFound);
    }

    /// <summary>Runs a query about one file, addressed as <c>path</c> or <c>rootName:path</c>.</summary>
    protected ToolExecutionResult QueryFile(
        string argumentsJson,
        ToolExecutionContext context,
        Func<WorkspaceRoot, string, IEnumerable<string>> linesOfFile,
        Func<string, string> nothingFound)
    {
        var address = Argument(argumentsJson, "path", "file", "filePath", "file_path");
        if (string.IsNullOrEmpty(address))
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'path' is required.");
        }

        var location = WorkspaceService.ResolveLocation(context.Workspace, address);
        if (!Index.HasIndex(location.Root.Path)) return new ToolExecutionResult(true, true, NoIndexMessage);

        var lines = linesOfFile(location.Root, location.RelativePath)
            .Take(MaxResults)
            .Select(line => location.IsMultiRoot ? $"{location.Root.Name}:{line}" : line)
            .ToList();
        return Finish([location.Root], lines, nothingFound(location.RelativePath));
    }

    protected static string Format(CodeSymbolInfo symbol) =>
        $"{symbol.Path}:{symbol.StartLine}-{symbol.EndLine}  {symbol.Kind} " +
        $"{(symbol.Container is null ? string.Empty : symbol.Container + ".")}{symbol.Name}  |  {symbol.Signature}";

    protected static string Format(CodeReferenceInfo reference) =>
        $"{reference.Path}:{reference.Line}  {reference.Kind} {reference.Target}" +
        (reference.FromSymbol is null ? string.Empty : $"  (in {reference.FromSymbol})");

    private ToolExecutionResult Finish(IReadOnlyList<WorkspaceRoot> roots, List<string> lines, string nothingFound)
    {
        bool building = roots.Any(r => Index.GetStatus(r.Path).State == CodeIndexStatus.StateIndexing);
        var note = building ? "\n[The index is still being built: results may be incomplete.]" : string.Empty;
        if (lines.Count == 0) return new ToolExecutionResult(true, true, nothingFound + note);

        var capped = lines.Count >= MaxResults ? $"\n[Showing the first {MaxResults} results; narrow the query for more.]" : string.Empty;
        return new ToolExecutionResult(true, true, string.Join("\n", lines) + capped + note);
    }
}
