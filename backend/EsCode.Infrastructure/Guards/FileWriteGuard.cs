using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Guards;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Guards;

/// <summary>
/// The file rules of issue #52, enforced inside the write tools so no prompt, hook or mode can skip them:
/// <list type="number">
/// <item><c>write_file</c>/<c>batch_write_files</c> only create NEW files: an existing real path (symlinks resolved,
/// case-insensitive where the file system is) is refused without touching the disk. A file the agent itself created
/// earlier in the same turn (see <see cref="AgentFileLedger"/>) may be overwritten.</item>
/// <item>Changes that touch protected content (<see cref="EditScopeGuard"/>, matched on the canonical real path) are
/// asked about (approval kind <c>edit</c>, one-time only); a rejection or a stopped turn leaves the disk unchanged.</item>
/// </list>
/// </summary>
public sealed class FileWriteGuard
{
    private const int MaxChangedLines = 80;

    private readonly IWorkspaceService _workspace;
    private readonly IDiffReviewService _diffs;
    private readonly ITerminalApprovalService _approvals;
    private readonly AgentFileLedger _ledger;

    public FileWriteGuard(IWorkspaceService workspace, IDiffReviewService diffs, ITerminalApprovalService approvals, AgentFileLedger ledger)
    {
        _workspace = workspace;
        _diffs = diffs;
        _approvals = approvals;
        _ledger = ledger;
    }

    /// <summary>Null when <c>write_file</c> may create the file; otherwise the refusal for the model.</summary>
    public string? CheckCreate(ToolExecutionContext context, WorkspaceFileLocation location)
    {
        var real = RealPath.Resolve(location.FullPath);
        if (real is null || RealPath.RelativeToRoot(location.Root.Path, location.FullPath) is null)
        {
            return $"Refused: the path '{location.Address}' could not be resolved safely inside the workspace (symlink or unreadable path). The file was not written.";
        }
        if (GitLayout.WouldFormGitDirectory(real))
        {
            return $"Refused: '{location.Address}' would create or change a git repository layout (HEAD/config/objects/refs); " +
                   "the agent never writes git internals. The file was not written.";
        }
        if (!RealPath.Exists(real) && !RealPath.Exists(location.FullPath)) return null;
        if (IsOwnNewFile(context, real)) return null;

        return $"Refused: '{location.Address}' already exists. write_file and batch_write_files only create NEW files and never overwrite " +
               "an existing one. To change it, call read_file and then edit_file with a targeted target/replacement for exactly the lines " +
               "the task needs; leave unrelated content (names, versions, dependencies, other code) untouched. The file was not changed.";
    }

    /// <summary>
    /// Null when the change may be written (no protected content, or the user approved it); otherwise the refusal.
    /// <paramref name="original"/> is the current content of an existing file, or null for a new one.
    /// </summary>
    public async Task<string?> AuthorizeChangeAsync(
        ToolExecutionContext context,
        WorkspaceFileLocation location,
        string? original,
        string proposed,
        CancellationToken ct)
    {
        var real = RealPath.Resolve(location.FullPath);
        var relative = RealPath.RelativeToRoot(location.Root.Path, location.FullPath);
        // An unresolvable path is matched as such: GuardPath treats it as protected.
        var guardPath = relative ?? "../" + location.RelativePath;
        if (original is not null && real is not null && IsOwnNewFile(context, real)) original = null;

        var unified = _diffs.GenerateUnifiedDiff(location.Address, original ?? string.Empty, proposed, out _, out int removed);
        var hits = EditScopeGuard.Evaluate(guardPath, original, proposed, removed, EditGuardThresholds.From(context.Settings));
        if (hits.Count == 0) return null;
        if (GuardPath.Normalize(guardPath).Path.Split('/').Contains(".git") || (real is not null && GitLayout.WouldFormGitDirectory(real)))
        {
            return $"Refused: '{location.Address}' is inside the repository's .git folder (its config can make git run commands). " +
                   "The agent never writes there; ask the user to make such a change. The file was not changed.";
        }

        var changed = unified.Replace("\r\n", "\n").Split('\n')
            .Skip(2)
            .Where(l => l.StartsWith('+') || l.StartsWith('-'))
            .Take(MaxChangedLines)
            .ToList();
        var warning = hits.Any(h => h.Rule == EditScopeGuard.LargeDeletionRule)
            ? "DİKKAT: Bu düzenleme dosyadan çok sayıda satır siliyor."
            : null;
        var guard = new ApprovalGuardInfo(hits, changed, location.Address, warning);
        var decision = await _approvals.RequestGuardedApprovalAsync(
            context.SessionId,
            PendingTerminalApprovalDto.KindEdit,
            location.Address,
            location.Root.Path,
            "Ajan korumalı içeriğe dokunan bir değişiklik yapmak istiyor; uygulanmadan önce onayınız gerekiyor.",
            guard,
            ct);

        if (decision != TerminalApprovalDecision.Reject) return null;
        return $"Refused: the change to '{location.Address}' touches protected content ({guard.RuleCodes}: " +
               $"{string.Join("; ", hits.SelectMany(h => h.Details).Take(5))}) and the user declined it (or no one could approve it). " +
               "The file was not changed. Do not retry this change; finish the task without touching protected content, or explain to the user why it is needed.";
    }

    /// <summary>
    /// True when a write to the location is the agent creating a file this turn: nothing exists there yet, or it is the
    /// agent's own new file of this turn. Call BEFORE writing; after the write pass the result to <see cref="RecordWrite"/>.
    /// </summary>
    public bool IsAgentCreation(ToolExecutionContext context, WorkspaceFileLocation location) =>
        IsNew(location) || (RealPath.Resolve(location.FullPath) is { } real && IsOwnNewFile(context, real));

    /// <summary>Records what the agent wrote to a file it created this turn (see <see cref="IsAgentCreation"/>).</summary>
    public void RecordWrite(ToolExecutionContext context, WorkspaceFileLocation location, bool agentCreation, string content)
    {
        if (!agentCreation || RealPath.Resolve(location.FullPath) is not { } real) return;
        _ledger.Record(context.TurnId, real, _workspace.ComputeSha256(content));
    }

    /// <summary>True when the path is the agent's own new file of this turn and still holds what the agent wrote.</summary>
    public bool IsOwnNewFile(ToolExecutionContext context, string real)
    {
        try
        {
            if (!File.Exists(real)) return false;
            return _ledger.IsOwnNewFile(context.TurnId, real, _workspace.ComputeSha256(File.ReadAllText(real)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when nothing exists at the real path yet.</summary>
    public static bool IsNew(WorkspaceFileLocation location) =>
        RealPath.Resolve(location.FullPath) is { } real && !RealPath.Exists(real) && !RealPath.Exists(location.FullPath);
}
