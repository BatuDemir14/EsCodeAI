using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class WriteFileTool : IToolHandler
{
    private readonly IDiffReviewService _diffReviewService;
    public WriteFileTool(IDiffReviewService diffReviewService) => _diffReviewService = diffReviewService;

    public string Name => "write_file";
    public string Description => "Create a new file or overwrite an existing file in the workspace with complete working code, recording a reviewable Diff Checkpoint.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative path to the file inside workspace" },
            content = new { type = "string", description = "Complete file content to write" }
        },
        required = new[] { "path", "content" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath", "filename", "file");
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'path' is required (e.g. {\"path\": \"src/index.ts\", \"content\": \"...\"}).");
        }

        var content = ListDirectoryTool.ExtractStringAny(argumentsJson, "content", "code", "text", "body") ?? string.Empty;

        var diff = await _diffReviewService.ProposeFileChangeAsync(
            context.WorkspacePath,
            path,
            content,
            context.Settings.ApplyChangesImmediatelyWithCheckpoint,
            context.SessionId,
            ct);

        var stateMsg = context.Settings.ApplyChangesImmediatelyWithCheckpoint
            ? $"Wrote '{diff.RelativePath}' (+{diff.AddedLines}/-{diff.RemovedLines}) with review checkpoint."
            : $"Staged pending diff for '{diff.RelativePath}' (+{diff.AddedLines}/-{diff.RemovedLines}) awaiting user Accept.";

        return new ToolExecutionResult(true, true, stateMsg, CreatedDiff: diff);
    }
}
