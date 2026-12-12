using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class ListDirectoryTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    public ListDirectoryTool(IWorkspaceService workspaceService) => _workspaceService = workspaceService;

    public string Name => "list_directory";
    public string Description => "List files and folders in the workspace or a subdirectory.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.ReadFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative directory path (use '.' for workspace root)" }
        }
    };

    public Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var rel = ExtractString(argumentsJson, "path") ?? ".";
        var full = _workspaceService.ValidateAndResolvePath(context.WorkspacePath, rel);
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

    internal static string? ExtractString(string json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
    }
}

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
            path = new { type = "string", description = "Relative path to the file" },
            startLine = new { type = "integer", description = "Optional 1-based start line" },
            endLine = new { type = "integer", description = "Optional 1-based end line (inclusive)" }
        },
        required = new[] { "path" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractString(argumentsJson, "path")
                   ?? throw new ArgumentException("Missing required parameter 'path'.");
        int? startLine = ExtractInt(argumentsJson, "startLine");
        int? endLine = ExtractInt(argumentsJson, "endLine");

        var content = await _workspaceService.ReadFileAsync(context.WorkspacePath, path, ct);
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

public sealed class SearchCodeTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    public SearchCodeTool(IWorkspaceService workspaceService) => _workspaceService = workspaceService;

    public string Name => "search_code";
    public string Description => "Search for a text or symbol query across all text files in the workspace.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.SearchCode;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            query = new { type = "string", description = "Text or identifier to search for" }
        },
        required = new[] { "query" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var query = ListDirectoryTool.ExtractString(argumentsJson, "query") ?? string.Empty;
        var hits = await _workspaceService.SearchInWorkspaceAsync(context.WorkspacePath, query, 40, ct);
        if (hits.Count == 0)
        {
            return new ToolExecutionResult(true, true, $"No matches found for '{query}'.");
        }
        var lines = hits.Select(h => $"{h.RelativePath}:{h.LineNumber}: {h.LinePreview}");
        return new ToolExecutionResult(true, true, string.Join("\n", lines));
    }
}

public sealed class WriteFileTool : IToolHandler
{
    private readonly IDiffReviewService _diffReviewService;
    public WriteFileTool(IDiffReviewService diffReviewService) => _diffReviewService = diffReviewService;

    public string Name => "write_file";
    public string Description => "Create a new file or overwrite an existing file in the workspace with full working code, creating a reviewable Diff Checkpoint.";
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
        var path = ListDirectoryTool.ExtractString(argumentsJson, "path")
                   ?? throw new ArgumentException("Missing 'path'.");
        var content = ListDirectoryTool.ExtractString(argumentsJson, "content") ?? string.Empty;

        var diff = await _diffReviewService.ProposeFileChangeAsync(
            context.WorkspacePath,
            path,
            content,
            context.Settings.ApplyChangesImmediatelyWithCheckpoint,
            context.SessionId,
            ct);

        var stateMsg = context.Settings.ApplyChangesImmediatelyWithCheckpoint
            ? $"Wrote '{diff.RelativePath}' (+{diff.AddedLines}/-{diff.RemovedLines}) with review checkpoint (Accept/Reject available)."
            : $"Staged pending diff for '{diff.RelativePath}' (+{diff.AddedLines}/-{diff.RemovedLines}) awaiting user Accept.";

        return new ToolExecutionResult(true, true, stateMsg, CreatedDiff: diff);
    }
}

public sealed class EditFileTool : IToolHandler
{
    private readonly IWorkspaceService _workspaceService;
    private readonly IDiffReviewService _diffReviewService;

    public EditFileTool(IWorkspaceService workspaceService, IDiffReviewService diffReviewService)
    {
        _workspaceService = workspaceService;
        _diffReviewService = diffReviewService;
    }

    public string Name => "edit_file";
    public string Description => "Replace an exact target snippet inside an existing file with replacement text, recording a reviewable Diff Checkpoint.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative path to existing file" },
            target = new { type = "string", description = "Exact existing snippet to replace" },
            replacement = new { type = "string", description = "New snippet to substitute" }
        },
        required = new[] { "path", "target", "replacement" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractString(argumentsJson, "path")
                   ?? throw new ArgumentException("Missing 'path'.");
        var target = ListDirectoryTool.ExtractString(argumentsJson, "target")
                     ?? throw new ArgumentException("Missing 'target'.");
        var replacement = ListDirectoryTool.ExtractString(argumentsJson, "replacement") ?? string.Empty;

        var current = await _workspaceService.ReadFileAsync(context.WorkspacePath, path, ct);
        if (!current.Contains(target, StringComparison.Ordinal))
        {
            var normalizedCurrent = current.Replace("\r\n", "\n");
            var normalizedTarget = target.Replace("\r\n", "\n");
            if (!normalizedCurrent.Contains(normalizedTarget, StringComparison.Ordinal))
            {
                return new ToolExecutionResult(true, false, $"Target snippet not found in '{path}'. Read the file first to verify exact contents.");
            }
            current = normalizedCurrent;
            target = normalizedTarget;
        }

        var updated = current.Replace(target, replacement, StringComparison.Ordinal);
        var diff = await _diffReviewService.ProposeFileChangeAsync(
            context.WorkspacePath,
            path,
            updated,
            context.Settings.ApplyChangesImmediatelyWithCheckpoint,
            context.SessionId,
            ct);

        return new ToolExecutionResult(
            true,
            true,
            $"Edited '{diff.RelativePath}' (+{diff.AddedLines}/-{diff.RemovedLines}) with review checkpoint.",
            CreatedDiff: diff);
    }
}

public sealed class RunTerminalTool : IToolHandler
{
    private readonly ITerminalService _terminalService;
    private readonly IModePolicyService _modePolicyService;

    public RunTerminalTool(ITerminalService terminalService, IModePolicyService modePolicyService)
    {
        _terminalService = terminalService;
        _modePolicyService = modePolicyService;
    }

    public string Name => "run_terminal";
    public string Description => "Execute a PowerShell / CLI command inside the active workspace directory (e.g., dotnet build, dotnet test, npm test).";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.RunReadOnlyTerminal;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            command = new { type = "string", description = "Command line to run in workspace" }
        },
        required = new[] { "command" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var cmd = ListDirectoryTool.ExtractString(argumentsJson, "command")
                  ?? throw new ArgumentException("Missing 'command'.");

        if (_terminalService.IsDeniedCommand(cmd, context.Settings))
        {
            return new ToolExecutionResult(false, false, $"Security Policy Denied command: '{cmd}' matches CommandDenylist.");
        }

        bool isReadOnly = _terminalService.IsReadOnlyCommand(cmd);
        if (!isReadOnly &&
            !_modePolicyService.IsPermissionGranted(context.ActiveMode, ToolPermissionFlags.RunMutatingTerminal, context.Settings))
        {
            return new ToolExecutionResult(
                false,
                false,
                $"Mode '{context.ActiveMode.Name}' only permits read-only terminal inspection; mutating command '{cmd}' was blocked.");
        }

        var res = await _terminalService.RunCommandAsync(
            context.WorkspacePath,
            cmd,
            Math.Clamp(context.Settings.AgentTimeoutSeconds, 10, 180),
            ct);

        var output = $"ExitCode: {res.ExitCode} ({res.DurationMs}ms){(res.TimedOut ? " [TIMED OUT]" : "")}\nSTDOUT:\n{res.StdOut}\nSTDERR:\n{res.StdErr}".Trim();
        return new ToolExecutionResult(true, res.ExitCode == 0 && !res.TimedOut, output);
    }
}

public sealed class GitStatusTool : IToolHandler
{
    private readonly IGitService _gitService;
    public GitStatusTool(IGitService gitService) => _gitService = gitService;

    public string Name => "git_status";
    public string Description => "Inspect Git branch, modified/staged files, and recent commits in the workspace.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.GitRead;
    public object ParametersSchema => new { type = "object", properties = new { } };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var st = await _gitService.GetStatusAsync(context.WorkspacePath, ct);
        if (!st.IsGitRepo)
        {
            return new ToolExecutionResult(true, true, "Workspace is not currently a Git repository.");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Branch: {st.CurrentBranch}");
        sb.AppendLine("Changed Files:");
        if (st.Changes.Count == 0) sb.AppendLine("  (working tree clean)");
        foreach (var c in st.Changes)
        {
            sb.AppendLine($"  {c.DisplayStatus} {c.RelativePath}");
        }
        return new ToolExecutionResult(true, true, sb.ToString());
    }
}

public sealed class GitDiffTool : IToolHandler
{
    private readonly IGitService _gitService;
    public GitDiffTool(IGitService gitService) => _gitService = gitService;

    public string Name => "git_diff";
    public string Description => "View git diff of uncommitted changes in the workspace or for a specific file.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.GitRead;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Optional relative file path" }
        }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var path = ListDirectoryTool.ExtractString(argumentsJson, "path");
        var diff = await _gitService.GetDiffAsync(context.WorkspacePath, path, staged: false, ct);
        return new ToolExecutionResult(true, true, string.IsNullOrWhiteSpace(diff) ? "(no unstaged diff)" : diff);
    }
}
