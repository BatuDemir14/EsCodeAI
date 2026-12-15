using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Guards;

namespace EsCode.Infrastructure.Tools;

public sealed class EditFileTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    private readonly IDiffReviewService _diffReviewService;
    private readonly FileWriteGuard _guard;

    public EditFileTool(IWorkspaceService workspaceService, IDiffReviewService diffReviewService, FileWriteGuard guard)
    {
        _workspaceService = workspaceService;
        _diffReviewService = diffReviewService;
        _guard = guard;
    }

    public string Name => "edit_file";
    public string Description => "Surgically replace one snippet (target/replacement) or multiple non-overlapping snippets (edits array) in an existing file. Change only what the task needs: edits to project identity/version fields, removal of dependencies or scripts, CI workflows, lock files, .env files and large deletions need the user's approval first.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative path to existing file (rootName:relative/path when the workspace has several roots)" },
            target = new { type = "string", description = "Existing snippet to replace (when making a single edit)" },
            replacement = new { type = "string", description = "New snippet to substitute (when making a single edit)" },
            edits = new
            {
                type = "array",
                description = "Optional array of multiple { target, replacement } edits to apply to this file in one call",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        target = new { type = "string" },
                        replacement = new { type = "string" }
                    },
                    required = new[] { "target", "replacement" }
                }
            }
        },
        required = new[] { "path" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath", "filename", "file");
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'path' is required.");
        }

        var editPairs = new List<(string Target, string Replacement)>();
        using (var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson))
        {
            if (doc.RootElement.TryGetProperty("edits", out var editsArr) && editsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in editsArr.EnumerateArray())
                {
                    var raw = item.GetRawText();
                    var t = ListDirectoryTool.ExtractStringAny(raw, "target", "old_str", "oldText", "search");
                    var r = ListDirectoryTool.ExtractStringAny(raw, "replacement", "new_str", "newText", "replace") ?? string.Empty;
                    if (!string.IsNullOrEmpty(t)) editPairs.Add((t, r));
                }
            }
        }

        if (editPairs.Count == 0)
        {
            var singleTarget = ListDirectoryTool.ExtractStringAny(argumentsJson, "target", "old_str", "oldText", "search");
            var singleReplacement = ListDirectoryTool.ExtractStringAny(argumentsJson, "replacement", "new_str", "newText", "replace") ?? string.Empty;
            if (string.IsNullOrEmpty(singleTarget))
            {
                return new ToolExecutionResult(true, false, "Parameter error: provide 'target' and 'replacement' (or 'edits' array).");
            }
            editPairs.Add((singleTarget, singleReplacement));
        }

        var location = _workspaceService.ResolveLocation(context.Workspace, path);
        var current = await _workspaceService.ReadFileAsync(location.Root.Path, location.RelativePath, ct);
        string working = current;

        foreach (var (target, replacement) in editPairs)
        {
            if (!TryApplySnippetReplacement(working, target, replacement, out var nextWorking))
            {
                var snippetPreview = target.Length > 80 ? target[..80] + "..." : target;
                return new ToolExecutionResult(
                    true,
                    false,
                    $"Target snippet not found in '{path}': \"{snippetPreview}\". Call read_file on '{path}' to check exact current lines.");
            }
            working = nextWorking;
        }

        if (await _guard.AuthorizeChangeAsync(context, location, current, working, ct) is { } declined)
        {
            return new ToolExecutionResult(false, false, declined);
        }

        bool agentCreation = _guard.IsAgentCreation(context, location);
        var diff = await _diffReviewService.ProposeFileChangeAsync(
            location,
            working,
            context.Settings.ApplyChangesImmediatelyWithCheckpoint,
            context.SessionId,
            ct);

        _guard.RecordWrite(context, location, agentCreation, working);

        return new ToolExecutionResult(
            true,
            true,
            $"Applied {editPairs.Count} edit(s) to '{location.Address}' (+{diff.AddedLines}/-{diff.RemovedLines}) with review checkpoint.",
            CreatedDiff: diff);
    }

    internal static bool TryApplySnippetReplacement(string content, string target, string replacement, out string updated)
    {
        // 1. Exact ordinal match
        if (content.Contains(target, StringComparison.Ordinal))
        {
            updated = ReplaceFirst(content, target, replacement);
            return true;
        }

        // 2. Line-ending normalized match
        var normContent = content.Replace("\r\n", "\n");
        var normTarget = target.Replace("\r\n", "\n");
        var normReplacement = replacement.Replace("\r\n", "\n");
        if (normContent.Contains(normTarget, StringComparison.Ordinal))
        {
            updated = ReplaceFirst(normContent, normTarget, normReplacement);
            return true;
        }

        // 3. Whitespace/indentation-tolerant trimmed line-sequence match
        var contentLines = normContent.Split('\n');
        var targetLines = normTarget.Trim('\n').Split('\n');
        if (targetLines.Length > 0 && targetLines.Length <= contentLines.Length)
        {
            for (int i = 0; i <= contentLines.Length - targetLines.Length; i++)
            {
                bool allMatch = true;
                for (int j = 0; j < targetLines.Length; j++)
                {
                    if (!string.Equals(contentLines[i + j].Trim(), targetLines[j].Trim(), StringComparison.Ordinal))
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    var before = contentLines.Take(i);
                    var after = contentLines.Skip(i + targetLines.Length);
                    var combined = new List<string>();
                    combined.AddRange(before);
                    combined.Add(normReplacement);
                    combined.AddRange(after);
                    updated = string.Join("\n", combined);
                    return true;
                }
            }
        }

        updated = content;
        return false;
    }

    private static string ReplaceFirst(string text, string search, string replace)
    {
        int idx = text.IndexOf(search, StringComparison.Ordinal);
        if (idx < 0) return text;
        return string.Concat(text.AsSpan(0, idx), replace, text.AsSpan(idx + search.Length));
    }
}
