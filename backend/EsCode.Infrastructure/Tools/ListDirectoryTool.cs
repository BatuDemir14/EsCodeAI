using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class ListDirectoryTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    public ListDirectoryTool(IWorkspaceService workspaceService) => _workspaceService = workspaceService;

    public string Name => "list_directory";
    public string Description => "List files and folders in the workspace or a subdirectory. In a workspace with several roots, calling it without a path lists the roots; use 'rootName:sub/dir' to list inside one.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.ReadFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative directory path (use '.' for the workspace root, 'rootName:' or 'rootName:sub/dir' with several roots)" }
        }
    };

    public Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var rel = ExtractStringAny(argumentsJson, "path", "dir", "directory", "folder") ?? ".";
        if (context.Workspace.Roots.Count > 1 && rel.Trim() is "" or "." or "/" or "\\")
        {
            return Task.FromResult(new ToolExecutionResult(true, true, DescribeRoots(context)));
        }

        var full = _workspaceService.ResolveLocation(context.Workspace, rel).FullPath;
        if (!Directory.Exists(full))
        {
            return Task.FromResult(new ToolExecutionResult(true, false, $"Directory not found: {rel}"));
        }

        var sb = new StringBuilder();
        foreach (var d in Directory.EnumerateDirectories(full).OrderBy(x => x))
        {
            var name = Path.GetFileName(d);
            if (context.Settings.IgnoredDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            sb.AppendLine($"[DIR]  {name}/");
        }
        foreach (var f in Directory.EnumerateFiles(full).OrderBy(x => x))
        {
            var fi = new FileInfo(f);
            sb.AppendLine($"[FILE] {fi.Name} ({fi.Length} bytes)");
        }
        return Task.FromResult(new ToolExecutionResult(true, true, sb.Length == 0 ? "(empty directory)" : sb.ToString()));
    }

    private static string DescribeRoots(ToolExecutionContext context)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Workspace roots (address files as rootName:relative/path):");
        foreach (var root in context.Workspace.Roots)
        {
            sb.AppendLine($"[ROOT] {root.Name}: ({root.Path})");
        }
        return sb.ToString();
    }

    internal static string? ExtractString(string json, string key)
        => ExtractStringAny(json, key);

    internal static string? ExtractStringAny(string json, params string[] keys)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;

        foreach (var key in keys)
        {
            if (doc.RootElement.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String)
            {
                return p.GetString();
            }
            // Case-insensitive fallback
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.String)
                {
                    return prop.Value.GetString();
                }
            }
        }
        return null;
    }
}
