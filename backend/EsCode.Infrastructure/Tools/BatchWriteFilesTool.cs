using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class BatchWriteFilesTool : IToolHandler
{
    private readonly IDiffReviewService _diffReviewService;
    public BatchWriteFilesTool(IDiffReviewService diffReviewService) => _diffReviewService = diffReviewService;

    public string Name => "batch_write_files";
    public string Description => "High-efficiency multi-file writer: create or overwrite multiple project files in a single tool call instead of writing one file per turn.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            files = new
            {
                type = "array",
                description = "List of files to write in one batch (up to 15 files per call)",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        path = new { type = "string", description = "Relative file path inside workspace" },
                        content = new { type = "string", description = "Complete working content of the file" }
                    },
                    required = new[] { "path", "content" }
                }
            }
        },
        required = new[] { "files" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'files' array is required.");
        }

        using var doc = JsonDocument.Parse(argumentsJson);
        if (!doc.RootElement.TryGetProperty("files", out var filesElem) || filesElem.ValueKind != JsonValueKind.Array)
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'files' must be an array of { path, content } objects.");
        }

        var diffs = new List<PendingDiffChange>();
        var summaries = new List<string>();

        foreach (var item in filesElem.EnumerateArray().Take(15))
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var rawItem = item.GetRawText();
            var path = ListDirectoryTool.ExtractStringAny(rawItem, "path", "file_path", "filePath", "filename", "file");
            if (string.IsNullOrWhiteSpace(path)) continue;
            var content = ListDirectoryTool.ExtractStringAny(rawItem, "content", "code", "text", "body") ?? string.Empty;

            var diff = await _diffReviewService.ProposeFileChangeAsync(
                context.WorkspacePath,
                path,
                content,
                context.Settings.ApplyChangesImmediatelyWithCheckpoint,
                context.SessionId,
                ct);

            diffs.Add(diff);
            summaries.Add($"{diff.RelativePath} (+{diff.AddedLines}/-{diff.RemovedLines})");
        }

        if (diffs.Count == 0)
        {
            return new ToolExecutionResult(true, false, "No valid { path, content } entries found in 'files'.");
        }

        return new ToolExecutionResult(
            true,
            true,
            $"Batch-wrote {diffs.Count} file(s): {string.Join(", ", summaries)}",
            CreatedDiff: diffs[0],
            CreatedDiffs: diffs);
    }
}
