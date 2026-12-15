using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Guards;
using EsCode.Application.Services.Permissions;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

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
    private readonly TurnWrittenFiles? _written;

    public FileWriteGuard(IWorkspaceService workspace, IDiffReviewService diffs, ITerminalApprovalService approvals, AgentFileLedger ledger, TurnWrittenFiles? written = null)
    {
        _written = written;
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
        if (GitInternalsRefusal(location, real) is { } gitRefusal)
        {
            RecordInAuto(context, location.Address, PermissionDecisionInfo.Refused, "Git iç dosyalarına hiçbir kipte yazılmaz.");
            return gitRefusal;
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
        // Always first: git internals are never written, whatever else the change looks like.
        if (GitInternalsRefusal(location, real) is { } gitRefusal)
        {
            RecordInAuto(context, location.Address, PermissionDecisionInfo.Refused, "Git iç dosyalarına hiçbir kipte yazılmaz.");
            return gitRefusal;
        }
        if (original is not null && real is not null && IsOwnNewFile(context, real)) original = null;

        var unified = _diffs.GenerateUnifiedDiff(location.Address, original ?? string.Empty, proposed, out _, out int removed);
        var hits = EditScopeGuard.Evaluate(guardPath, original, proposed, removed, EditGuardThresholds.From(context.Settings));
        if (hits.Count == 0) return null;

        var changed = unified.Replace("\r\n", "\n").Split('\n')
            .Skip(2)
            .Where(l => l.StartsWith('+') || l.StartsWith('-'))
            .Take(MaxChangedLines)
            .ToList();
        var warning = hits.Any(h => h.Rule == EditScopeGuard.LargeDeletionRule)
            ? "DİKKAT: Bu düzenleme dosyadan çok sayıda satır siliyor."
            : null;
        var guard = new ApprovalGuardInfo(hits, changed, location.Address, warning);
        RecordInAuto(context, location.Address, PermissionDecisionInfo.Asked,
            $"Korumalı içeriğe dokunan değişiklik ({guard.RuleCodes}); her kipte sorulur.");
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

    /// <summary>Auto mode shows every decision in the turn trace (issue #55); these are the guards' hard floor.</summary>
    private static void RecordInAuto(ToolExecutionContext context, string address, string verdict, string reason)
    {
        if (context.Permissions is { IsAuto: true } scope)
        {
            scope.Record("edit", address, verdict, PermissionDecisionInfo.ByRules, reason);
        }
    }

    /// <summary>
    /// The refusal for a path inside git internals: a <c>.git</c> segment (any case), the real path inside the located
    /// repository's git or common directory (symlinks resolved, compared case-insensitively), or a path that would form a
    /// git directory layout (<see cref="GitLayout"/>). Null otherwise.
    /// </summary>
    private static string? GitInternalsRefusal(WorkspaceFileLocation location, string? real)
    {
        bool inside = location.RelativePath.Replace('\\', '/').Split('/').Any(s => s.Equals(".git", StringComparison.OrdinalIgnoreCase));
        if (!inside && real is not null)
        {
            var repo = Git.GitRepositoryLocator.Find(location.Root.Path);
            inside = repo is not null && (IsUnder(real, repo.GitDir) || IsUnder(real, repo.CommonDir));
            inside |= GitLayout.WouldFormGitDirectory(real);
        }
        if (real is null && !inside) return null;
        return inside
            ? $"Refused: '{location.Address}' is inside git internals (a .git folder or a git directory layout; its config and hooks " +
              "can make git run commands). The agent never writes there; ask the user to make such a change. The file was not changed."
            : null;
    }

    private static bool IsUnder(string path, string folder)
    {
        var resolvedFolder = RealPath.Resolve(folder) ?? folder;
        var relative = Path.GetRelativePath(resolvedFolder, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative)) ||
               path.StartsWith(resolvedFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when a write to the location is the agent creating a file this turn: nothing exists there yet, or it is the
    /// agent's own new file of this turn. Call BEFORE writing; after the write pass the result to <see cref="RecordWrite"/>.
    /// </summary>
    public bool IsAgentCreation(ToolExecutionContext context, WorkspaceFileLocation location) =>
        IsNew(location) || (RealPath.Resolve(location.FullPath) is { } real && IsOwnNewFile(context, real));

    /// <summary>
    /// Records every write's canonical path for the turn, and what the agent wrote to a file it created this turn (see
    /// <see cref="IsAgentCreation"/>).
    /// </summary>
    public void RecordWrite(ToolExecutionContext context, WorkspaceFileLocation location, bool agentCreation, string content)
    {
        // Every write (issue #55): the canonical path the tool resolved, for Auto mode's rules about config files.
        _written?.Record(context.TurnId, RealPath.Resolve(location.FullPath) ?? Path.GetFullPath(location.FullPath));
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
