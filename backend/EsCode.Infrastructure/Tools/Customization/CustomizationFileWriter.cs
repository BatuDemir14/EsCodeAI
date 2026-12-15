using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Guards;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary>
/// The single write path of the customisation tools (skills, slash commands, rules, hooks). It is the path
/// <c>write_file</c> and <c>edit_file</c> take: <see cref="FileWriteGuard"/> (new-file check, protected content asked
/// about in every mode, git internals refused) and then a reviewable diff checkpoint, so the permission mode, the review
/// panel and the turn trace treat these writes exactly like any other file change.
/// </summary>
public sealed class CustomizationFileWriter
{
    private readonly IWorkspaceService _workspace;
    private readonly IDiffReviewService _diffs;
    private readonly FileWriteGuard _guard;

    public CustomizationFileWriter(IWorkspaceService workspace, IDiffReviewService diffs, FileWriteGuard guard)
    {
        _workspace = workspace;
        _diffs = diffs;
        _guard = guard;
    }

    /// <summary>
    /// The location of <paramref name="relativePath"/> in the root named <paramref name="rootName"/> (the first root
    /// when it is empty), or the error for the model.
    /// </summary>
    public (WorkspaceFileLocation? Location, string? Error) Resolve(ToolExecutionContext context, string? rootName, string relativePath)
    {
        var roots = context.Workspace.Roots;
        if (roots.Count == 0) return (null, "No workspace folder is open; ask the user to open one first.");
        string address = relativePath;
        if (roots.Count > 1)
        {
            var name = string.IsNullOrWhiteSpace(rootName) ? roots[0].Name : rootName.Trim();
            address = $"{name}:{relativePath}";
        }
        try
        {
            return (_workspace.ResolveLocation(context.Workspace, address), null);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>The current content of the file, or null when it does not exist.</summary>
    public async Task<string?> ReadExistingAsync(WorkspaceFileLocation location, CancellationToken ct)
    {
        if (!File.Exists(location.FullPath)) return null;
        return await _workspace.ReadFileAsync(location.Root.Path, location.RelativePath, ct);
    }

    /// <summary>
    /// Writes <paramref name="content"/> through the guard. <paramref name="original"/> is the current content of an
    /// existing file (an update), or null to create a new one.
    /// </summary>
    public async Task<ToolExecutionResult> WriteAsync(
        ToolExecutionContext context,
        WorkspaceFileLocation location,
        string? original,
        string content,
        string doneNote,
        CancellationToken ct)
    {
        if (original is null && _guard.CheckCreate(context, location) is { } refusal)
        {
            return new ToolExecutionResult(false, false, refusal);
        }
        if (await _guard.AuthorizeChangeAsync(context, location, original, content, ct) is { } declined)
        {
            return new ToolExecutionResult(false, false, declined);
        }

        bool agentCreation = _guard.IsAgentCreation(context, location);
        var diff = await _diffs.ProposeFileChangeAsync(
            location,
            content,
            context.Settings.ApplyChangesImmediatelyWithCheckpoint,
            context.SessionId,
            ct);
        _guard.RecordWrite(context, location, agentCreation, content);

        var state = context.Settings.ApplyChangesImmediatelyWithCheckpoint
            ? $"Wrote '{location.Address}' (+{diff.AddedLines}/-{diff.RemovedLines}) with a review checkpoint."
            : $"Staged '{location.Address}' (+{diff.AddedLines}/-{diff.RemovedLines}) as a pending change; it takes effect when the user accepts it.";
        return new ToolExecutionResult(true, true, $"{state} {doneNote}", CreatedDiff: diff);
    }

    /// <summary>
    /// Creates <paramref name="relativePath"/>, or replaces it when it exists and <paramref name="replace"/> is set;
    /// an existing file without <paramref name="replace"/> is left alone and the model is told how to proceed.
    /// </summary>
    public async Task<ToolExecutionResult> SaveAsync(
        ToolExecutionContext context,
        string? rootName,
        string relativePath,
        string content,
        bool replace,
        string doneNote,
        CancellationToken ct)
    {
        var (location, error) = Resolve(context, rootName, relativePath);
        if (location is null) return new ToolExecutionResult(true, false, error!);
        var existing = await ReadExistingAsync(location, ct);
        if (existing is not null && !replace)
        {
            return new ToolExecutionResult(true, false,
                $"'{location.Address}' already exists; nothing was written. If the user asked to change it, read it with read_file " +
                "and call this tool again with replace=true and the complete new content. Otherwise choose another name.");
        }
        if (existing is not null && existing.Replace("\r\n", "\n") == content)
        {
            return new ToolExecutionResult(true, true, $"'{location.Address}' already has exactly this content; nothing changed.");
        }
        return await WriteAsync(context, location, existing, content, doneNote, ct);
    }
}
