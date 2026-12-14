using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// The agent can write inside its worktree, so the worktree's <c>.git</c> file (the pointer to its administrative
/// folder) is never trusted: before every Git call for a job it must still be a plain file holding exactly the
/// <c>gitdir:</c> line recorded at creation, and that folder must be <c>&lt;user repo&gt;/.git/worktrees/&lt;name&gt;</c>.
/// Git is then run with that folder and the worktree given explicitly, so it reads only the user's repository.
/// </summary>
public sealed class WorktreeIntegrity
{
    private readonly WorktreeGitRunner _git;

    public WorktreeIntegrity(WorktreeGitRunner git)
    {
        _git = git;
    }

    /// <summary>The administrative folder a worktree's <c>.git</c> file names; throws when the file is not a plain one-line pointer.</summary>
    public static string ReadPointer(string worktreePath)
    {
        var gitFile = new FileInfo(Path.Combine(worktreePath, ".git"));
        if (!gitFile.Exists || gitFile.LinkTarget is not null || gitFile.Attributes.HasFlag(FileAttributes.ReparsePoint) || gitFile.Length > 4096)
        {
            throw Tampered();
        }
        var text = File.ReadAllText(gitFile.FullName).TrimEnd('\n', '\r');
        if (!text.StartsWith("gitdir: ", StringComparison.Ordinal) || text.Contains('\n'))
        {
            throw Tampered();
        }
        return text["gitdir: ".Length..];
    }

    /// <summary>Checks a freshly created worktree and returns its administrative folder.</summary>
    public async Task<string> ReadNewAsync(string repositoryRoot, string worktreePath, CancellationToken ct)
    {
        var gitDir = ReadPointer(worktreePath);
        await EnsureAdministrativeFolderAsync(repositoryRoot, gitDir, ct);
        return gitDir;
    }

    public async Task VerifyAsync(JobWorktree worktree, CancellationToken ct)
    {
        if (!string.Equals(ReadPointer(worktree.WorktreePath), worktree.GitDir, StringComparison.Ordinal)) throw Tampered();
        await EnsureAdministrativeFolderAsync(worktree.RepositoryRoot, worktree.GitDir, ct);
    }

    /// <summary>Variables that make Git use exactly the recorded repository and worktree, and no system configuration.</summary>
    public static Dictionary<string, string> Environment(JobWorktree worktree) => new(StringComparer.Ordinal)
    {
        ["GIT_DIR"] = worktree.GitDir,
        ["GIT_WORK_TREE"] = worktree.WorktreePath,
        ["GIT_CONFIG_NOSYSTEM"] = "1"
    };

    /// <summary>The user's common Git folder (<c>.git</c>), asked from the repository's own top folder.</summary>
    public async Task<string?> CommonDirAsync(string repositoryRoot, CancellationToken ct)
    {
        var common = await _git.RunAsync(repositoryRoot, ["rev-parse", "--path-format=absolute", "--git-common-dir"], ct);
        return common.Succeeded ? WorkspacePathGuard.ResolveRealPath(common.Trimmed) : null;
    }

    private async Task EnsureAdministrativeFolderAsync(string repositoryRoot, string gitDir, CancellationToken ct)
    {
        var common = await CommonDirAsync(repositoryRoot, ct);
        var real = WorkspacePathGuard.ResolveRealPath(gitDir);
        var parent = real is null ? null : Path.GetDirectoryName(real);
        if (common is null || parent is null ||
            !string.Equals(Path.GetFileName(parent), "worktrees", StringComparison.Ordinal) ||
            !string.Equals(Path.GetDirectoryName(parent), Path.TrimEndingDirectorySeparator(common), StringComparison.Ordinal))
        {
            throw Tampered();
        }
    }

    private static WorktreeSafetyException Tampered() => new(
        "İşin çalışma kopyasındaki .git bağlantısı değiştirilmiş; güvenlik için Git bu kopyada çalıştırılmadı. İşi atabilirsiniz.",
        tampered: true);
}
