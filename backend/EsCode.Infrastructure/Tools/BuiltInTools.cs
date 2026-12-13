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
        var rel = ExtractStringAny(argumentsJson, "path", "dir", "directory", "folder") ?? ".";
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
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath", "filename", "file")
                   ?? throw new ArgumentException("Missing required parameter 'path'.");
        int? startLine = ExtractInt(argumentsJson, "startLine") ?? ExtractInt(argumentsJson, "start_line");
        int? endLine = ExtractInt(argumentsJson, "endLine") ?? ExtractInt(argumentsJson, "end_line");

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
    public string Description => "Search for a text or symbol query across all text files in the workspace (ranked by symbol declarations and relevance).";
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
        var query = ListDirectoryTool.ExtractStringAny(argumentsJson, "query", "pattern", "search", "q") ?? string.Empty;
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
    public string Description => "Surgically replace one snippet (target/replacement) or multiple non-overlapping snippets (edits array) in an existing file.";
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;
    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            path = new { type = "string", description = "Relative path to existing file" },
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

        var current = await _workspaceService.ReadFileAsync(context.WorkspacePath, path, ct);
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

        var diff = await _diffReviewService.ProposeFileChangeAsync(
            context.WorkspacePath,
            path,
            working,
            context.Settings.ApplyChangesImmediatelyWithCheckpoint,
            context.SessionId,
            ct);

        return new ToolExecutionResult(
            true,
            true,
            $"Applied {editPairs.Count} edit(s) to '{diff.RelativePath}' (+{diff.AddedLines}/-{diff.RemovedLines}) with review checkpoint.",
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

public sealed class RunTerminalTool : IToolHandler
{
    private readonly ITerminalService _terminalService;
    private readonly IModePolicyService _modePolicyService;
    private readonly ITerminalApprovalService _approvalService;
    private readonly ISettingsService _settingsService;

    public RunTerminalTool(
        ITerminalService terminalService,
        IModePolicyService modePolicyService,
        ITerminalApprovalService approvalService,
        ISettingsService settingsService)
    {
        _terminalService = terminalService;
        _modePolicyService = modePolicyService;
        _approvalService = approvalService;
        _settingsService = settingsService;
    }

    public string Name => "run_terminal";
    public string Description => "Execute a PowerShell / CLI command inside the active workspace directory (e.g., npm install, npm run build, dotnet build, dotnet test).";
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
        var cmd = ListDirectoryTool.ExtractStringAny(argumentsJson, "command", "cmd", "script");
        if (string.IsNullOrWhiteSpace(cmd))
        {
            return new ToolExecutionResult(true, false, "Parameter error: 'command' is required.");
        }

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

        // Interactive User Approval Gate (respects TerminalApprovalPolicy & CommandAllowlist in Settings!)
        var latestSettings = await _settingsService.GetSettingsAsync(ct);
        if (_approvalService.RequiresApproval(cmd, latestSettings))
        {
            var decision = await _approvalService.RequestApprovalAsync(
                context.SessionId,
                context.WorkspacePath,
                cmd,
                "Agent terminal komutu çalıştırmak için onayınızı bekliyor.",
                ct);

            if (decision == TerminalApprovalDecision.Reject)
            {
                return new ToolExecutionResult(
                    false,
                    false,
                    $"User declined terminal command '{cmd}'. Respect the user's decision and do NOT retry the same command.");
            }

            if (decision == TerminalApprovalDecision.ApproveAndAllowAlways)
            {
                latestSettings.TerminalApprovalPolicy = "auto_all";
                latestSettings.RequireApprovalForMutatingCommands = false;
                await _settingsService.SaveSettingsAsync(latestSettings, ct);
            }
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
        var path = ListDirectoryTool.ExtractStringAny(argumentsJson, "path", "file_path", "filePath");
        var diff = await _gitService.GetDiffAsync(context.WorkspacePath, path, staged: false, ct);
        return new ToolExecutionResult(true, true, string.IsNullOrWhiteSpace(diff) ? "(no unstaged diff)" : diff);
    }
}
