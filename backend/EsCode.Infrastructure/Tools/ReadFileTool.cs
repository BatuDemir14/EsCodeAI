using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class ReadFileTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    private const int DefaultMaxLinesPerRead = 450;
    private const int MaxCharsPerRead = 18000;

    public ReadFileTool(IWorkspaceService workspaceService) => _workspaceService = workspaceService;

    public string Name => "read_file";
    public string Description => "Read UTF-8 contents of a file inside the workspace (supports optional startLine and endLine for large files).";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.ReadFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative path to the file (rootName:relative/path when the workspace has several roots)" },
            startLine = new { type = "integer", description = "Optional 1-based start line" },
            endLine = new { type = "integer", description = "Optional 1-based end line (inclusive)" }
        },
        required = new[] { "path" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath", "filename", "file")
                   ?? throw new ArgumentException("Missing required parameter 'path'.");
        int? startLine = ExtractInt(argumentsJson, "startLine") ?? ExtractInt(argumentsJson, "start_line");
        int? endLine = ExtractInt(argumentsJson, "endLine") ?? ExtractInt(argumentsJson, "end_line");

        var location = _workspaceService.ResolveLocation(context.Workspace, path);
        var content = await _workspaceService.ReadFileAsync(location.Root.Path, location.RelativePath, ct);
        var lines = content.Replace("\r\n", "\n").Split('\n');
        int totalLines = lines.Length;

        int s = Math.Clamp(startLine ?? 1, 1, Math.Max(1, totalLines));
        int e = Math.Clamp(endLine ?? (s + DefaultMaxLinesPerRead - 1), s, Math.Max(1, totalLines));
        if (e - s + 1 > DefaultMaxLinesPerRead)
        {
            e = s + DefaultMaxLinesPerRead - 1;
        }

        var slice = string.Join("\n", lines.Skip(s - 1).Take(e - s + 1));
        if (slice.Length > MaxCharsPerRead)
        {
            slice = slice[..MaxCharsPerRead] + "\n... [line range truncated at 18KB; request smaller line range]";
        }

        if (s > 1 || e < totalLines)
        {
            slice = $"[Showing lines {s}-{e} of {totalLines} in {path}. Pass startLine/endLine to read other sections.]\n" + slice;
        }

        return new ToolExecutionResult(true, true, slice);
    }

    private static int? ExtractInt(string json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v)
            ? v
            : null;
    }
}
