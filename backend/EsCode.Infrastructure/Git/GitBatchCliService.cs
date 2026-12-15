using EsCode.Application.Interfaces;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Git;

/// <summary>
/// The Git panel's bulk actions. Writes run as <see cref="GitInvocationKind.UserWrite"/> (the human started them, so
/// repository hooks run like with normal git); reads are hardened. Paths are validated with
/// <see cref="IWorkspaceService.ValidateAndResolvePath"/>, passed after <c>--</c> as separate process arguments and
/// with <c>GIT_LITERAL_PATHSPECS=1</c>, so a file name is never read as an option, a glob or pathspec magic.
/// </summary>
public sealed class GitBatchCliService : IGitBatchService
{
    /// <summary>Keeps every command line well below the Windows limit (32 767 characters).</summary>
    private const int MaxPathCharsPerCall = 20_000;

    private readonly IWorkspaceService _workspaceService;

    public GitBatchCliService(IWorkspaceService workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public Task<(bool Success, string Output)> StagePathsAsync(string workspaceRoot, IReadOnlyList<string> paths, CancellationToken ct = default)
        => RunChunkedAsync(workspaceRoot, ["add", "-A"], Normalize(workspaceRoot, paths), ct);

    public async Task<(bool Success, string Output)> UnstagePathsAsync(string workspaceRoot, IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        var clean = Normalize(workspaceRoot, paths);
        // Before the first commit there is no HEAD to restore the index from: take the files out of the index instead.
        string[] command = await HasHeadAsync(workspaceRoot, ct) ? ["restore", "--staged"] : ["rm", "--cached", "-r", "-q"];
        return await RunChunkedAsync(workspaceRoot, command, clean, ct);
    }

    public async Task<(bool Success, string Output)> UnstageAllAsync(string workspaceRoot, CancellationToken ct = default)
    {
        string[] args = await HasHeadAsync(workspaceRoot, ct) ? ["reset", "-q"] : ["rm", "--cached", "-r", "-q", "--", "."];
        return Result(await GitProcess.RunAsync(workspaceRoot, args, GitInvocationKind.UserWrite, ct, literalPathspecs: true));
    }

    public async Task<(bool Success, string Output)> DiscardPathsAsync(
        string workspaceRoot,
        IReadOnlyList<string> paths,
        bool deleteUntracked,
        CancellationToken ct = default)
    {
        var clean = Normalize(workspaceRoot, paths);
        var untrackedEntries = await ListUntrackedAsync(workspaceRoot, ct);
        if (untrackedEntries is null) return (false, "git ls-files failed: the untracked files could not be listed.");

        var untracked = clean.Where(p => IsUntracked(p, untrackedEntries)).ToList();
        var tracked = clean.Except(untracked, StringComparer.Ordinal).ToList();
        var outputs = new List<string>();

        if (tracked.Count > 0)
        {
            // Back to the staged version of each file (VS Code "Discard Changes"); the index is left as it is.
            var restored = await RunChunkedAsync(workspaceRoot, ["restore", "--worktree"], tracked, ct);
            if (!restored.Success) return restored;
            if (restored.Output.Length > 0) outputs.Add(restored.Output);
        }

        if (untracked.Count > 0 && deleteUntracked)
        {
            // Only the listed untracked files/folders; never ignored files (-x) or nested repositories (-ff).
            var deleted = await RunChunkedAsync(workspaceRoot, ["clean", "-f", "-d", "-q"], untracked, ct);
            if (!deleted.Success) return deleted;
        }
        else if (untracked.Count > 0)
        {
            outputs.Add($"{untracked.Count} untracked file(s) were kept (deleting them was not confirmed).");
            if (tracked.Count == 0) return (false, string.Join('\n', outputs));
        }

        return (true, string.Join('\n', outputs));
    }

    public async Task<(bool Success, string Output)> StashPathsAsync(
        string workspaceRoot,
        IReadOnlyList<string> paths,
        string? message,
        CancellationToken ct = default)
    {
        var clean = Normalize(workspaceRoot, paths);
        var args = new List<string> { "stash", "push", "-u" };
        if (!string.IsNullOrWhiteSpace(message))
        {
            args.Add("-m");
            args.Add(message.Trim());
        }
        // One stash for all files: the list goes through stdin, so its length is not limited by the command line.
        args.Add("--pathspec-from-file=-");
        args.Add("--pathspec-file-nul");
        var input = string.Join('\0', clean) + "\0";
        return Result(await GitProcess.RunAsync(workspaceRoot, args, GitInvocationKind.UserWrite, ct, literalPathspecs: true, standardInput: input));
    }

    public async Task<IReadOnlyList<GitStashEntry>> ListStashesAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await GitProcess.RunAsync(workspaceRoot, ["stash", "list", "--format=%gd%x1f%gs%x1f%cr"], GitInvocationKind.Hardened, ct);
        return res.ExitCode == 0 ? GitStashListParser.Parse(res.StdOut) : [];
    }

    public Task<(bool Success, string Output)> ApplyStashAsync(string workspaceRoot, string stashRef, CancellationToken ct = default)
        => RunStashCommandAsync(workspaceRoot, "apply", stashRef, ct);

    public Task<(bool Success, string Output)> PopStashAsync(string workspaceRoot, string stashRef, CancellationToken ct = default)
        => RunStashCommandAsync(workspaceRoot, "pop", stashRef, ct);

    public Task<(bool Success, string Output)> DropStashAsync(string workspaceRoot, string stashRef, CancellationToken ct = default)
        => RunStashCommandAsync(workspaceRoot, "drop", stashRef, ct);

    private static async Task<(bool Success, string Output)> RunStashCommandAsync(string workspaceRoot, string verb, string stashRef, CancellationToken ct)
    {
        if (!GitStashListParser.IsValidRef(stashRef))
        {
            throw new ArgumentException($"Invalid stash reference '{stashRef}'. Expected stash@{{n}}.", nameof(stashRef));
        }
        return Result(await GitProcess.RunAsync(workspaceRoot, ["stash", verb, stashRef], GitInvocationKind.UserWrite, ct));
    }

    /// <summary>Validates every path and returns them relative to <paramref name="workspaceRoot"/> with forward slashes.</summary>
    private List<string> Normalize(string workspaceRoot, IReadOnlyList<string>? paths)
    {
        if (paths is null || paths.Count == 0) throw new ArgumentException("At least one path is required.", nameof(paths));

        var root = _workspaceService.ValidateAndResolvePath(workspaceRoot, ".");
        var result = new List<string>(paths.Count);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Any(c => c == '\0' || c == '\n' || c == '\r'))
            {
                throw new ArgumentException("A path is empty or contains control characters.", nameof(paths));
            }

            string full;
            try
            {
                full = _workspaceService.ValidateAndResolvePath(workspaceRoot, path);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new ArgumentException(ex.Message, nameof(paths), ex);
            }

            var relative = Path.GetRelativePath(root, full).Replace('\\', '/');
            if (relative is "." or "") throw new ArgumentException("The repository folder itself is not a file path.", nameof(paths));
            if (!result.Contains(relative, StringComparer.Ordinal)) result.Add(relative);
        }
        return result;
    }

    /// <summary>Runs <c>git command -- paths</c> in as many calls as the command-line limit needs.</summary>
    private static async Task<(bool Success, string Output)> RunChunkedAsync(string workspaceRoot, string[] command, List<string> paths, CancellationToken ct)
    {
        var outputs = new List<string>();
        var start = 0;
        while (start < paths.Count)
        {
            var args = new List<string>(command) { "--" };
            var length = 0;
            var end = start;
            while (end < paths.Count && (end == start || length + paths[end].Length < MaxPathCharsPerCall))
            {
                length += paths[end].Length + 3;
                args.Add(paths[end]);
                end++;
            }

            var result = Result(await GitProcess.RunAsync(workspaceRoot, args, GitInvocationKind.UserWrite, ct, literalPathspecs: true));
            if (!result.Success) return result;
            if (result.Output.Length > 0) outputs.Add(result.Output);
            start = end;
        }
        return (true, string.Join('\n', outputs));
    }

    private static async Task<bool> HasHeadAsync(string workspaceRoot, CancellationToken ct)
    {
        var res = await GitProcess.RunAsync(workspaceRoot, ["rev-parse", "--verify", "-q", "HEAD"], GitInvocationKind.Hardened, ct);
        return res.ExitCode == 0;
    }

    /// <summary>Untracked, not ignored entries; a folder whose content is all untracked is one entry ending in "/".</summary>
    private static async Task<HashSet<string>?> ListUntrackedAsync(string workspaceRoot, CancellationToken ct)
    {
        var res = await GitProcess.RunAsync(
            workspaceRoot,
            ["ls-files", "-z", "--others", "--exclude-standard", "--directory", "--no-empty-directory"],
            GitInvocationKind.Hardened,
            ct);
        if (res.ExitCode != 0) return null;
        return res.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsUntracked(string path, HashSet<string> untrackedEntries) =>
        untrackedEntries.Contains(path) ||
        untrackedEntries.Contains(path + "/") ||
        untrackedEntries.Any(e => e.EndsWith('/') && path.StartsWith(e, StringComparison.Ordinal));

    private static (bool Success, string Output) Result((int ExitCode, string StdOut, string StdErr) res) =>
        (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
}
