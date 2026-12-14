using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Creates, commits and removes the worktrees of background jobs in the user's repository (see
/// <see cref="IWorktreeService"/>); reviewing and merging are delegated to <see cref="GitJobDiffReader"/> and
/// <see cref="GitJobMerger"/>. Only paths under <see cref="WorktreesDirectory"/> and branches named
/// <c>escode/…</c> are ever removed.
/// </summary>
public sealed class GitWorktreeService : IWorktreeService
{
    private static readonly string[] InProgressMarkers =
        ["MERGE_HEAD", "REBASE_HEAD", "rebase-merge", "rebase-apply", "CHERRY_PICK_HEAD", "REVERT_HEAD", "BISECT_LOG"];

    private readonly WorktreeGitRunner _git;
    private readonly WorktreeOptions _options;
    private readonly IAppDataPaths _paths;
    private readonly GitJobDiffReader _diffs;
    private readonly GitJobMerger _merger;
    private readonly WorktreeIntegrity _integrity;
    private readonly GitAttributesReader _attributes;
    private readonly GitCheckAttr _checkAttr;

    public GitWorktreeService(WorktreeGitRunner git, WorktreeOptions options, IAppDataPaths paths)
    {
        _git = git;
        _options = options;
        _paths = paths;
        _diffs = new GitJobDiffReader(git, options);
        _integrity = new WorktreeIntegrity(git);
        _attributes = new GitAttributesReader(git);
        _checkAttr = new GitCheckAttr(git);
        _merger = new GitJobMerger(git, this, _attributes);
    }

    public string WorktreesDirectory => Path.Combine(_paths.DataRoot, "worktrees");

    public async Task<WorktreeInspection> InspectAsync(string rootPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return WorktreeInspection.Unavailable("Klasör bulunamadı.");
        }
        var realRoot = WorkspacePathGuard.ResolveRealPath(rootPath) ?? rootPath;
        if (IsOurWorktreePath(realRoot))
        {
            return WorktreeInspection.Unavailable("Bu klasör zaten EsCode'un bir arka plan işi çalışma kopyası.");
        }

        var inside = await _git.RunAsync(realRoot, ["rev-parse", "--is-inside-work-tree"], ct);
        var bare = await _git.RunAsync(realRoot, ["rev-parse", "--is-bare-repository"], ct);
        if (bare.Succeeded && bare.Trimmed == "true")
        {
            return WorktreeInspection.Unavailable("Bu kök çıplak (bare) bir Git deposu; arka plan işi çalıştırılamaz.");
        }
        if (!inside.Succeeded || inside.Trimmed != "true")
        {
            return WorktreeInspection.Unavailable("Bu kök bir Git deposu değil; arka plan işi için izole çalışma kopyası (worktree) oluşturulamaz.");
        }

        var top = await _git.RunAsync(realRoot, ["rev-parse", "--show-toplevel"], ct);
        var prefix = await _git.RunAsync(realRoot, ["rev-parse", "--show-prefix"], ct);
        var gitDir = await _git.RunAsync(realRoot, ["rev-parse", "--absolute-git-dir"], ct);
        if (!top.Succeeded || !gitDir.Succeeded)
        {
            return WorktreeInspection.Unavailable("Git deposu okunamadı: " + (top.StandardError + gitDir.StandardError).Trim());
        }

        foreach (var marker in InProgressMarkers)
        {
            var markerPath = Path.Combine(gitDir.Trimmed, marker);
            if (File.Exists(markerPath) || Directory.Exists(markerPath))
            {
                return WorktreeInspection.Unavailable("Depoda yarım kalmış bir birleştirme, rebase ya da benzeri işlem var; önce onu tamamlayın veya iptal edin.");
            }
        }

        var head = await _git.RunAsync(realRoot, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], ct);
        if (!head.Succeeded || head.Trimmed.Length == 0)
        {
            return WorktreeInspection.Unavailable("Depoda henüz commit yok; arka plan işi bir commit'ten başlar.");
        }
        var branch = await _git.RunAsync(realRoot, ["symbolic-ref", "--quiet", "--short", "HEAD"], ct);

        var repositoryRoot = WorkspacePathGuard.ResolveRealPath(top.Trimmed) ?? top.Trimmed;
        return new WorktreeInspection(
            true,
            null,
            repositoryRoot,
            prefix.Succeeded ? prefix.Trimmed.TrimEnd('/') : string.Empty,
            head.Trimmed,
            branch.Succeeded && branch.Trimmed.Length > 0 ? branch.Trimmed : null);
    }

    public async Task<WorktreeCreation> CreateAsync(WorktreeInspection repository, string jobId, string shortName, CancellationToken ct = default)
    {
        if (!repository.IsAvailable) throw new InvalidOperationException(repository.Reason);

        var parent = Path.Combine(WorktreesDirectory, WorktreeNames.RepositoryHash(repository.RepositoryRoot));
        var path = Path.Combine(parent, jobId);
        if (WorkspacePathGuard.IsInside(repository.RepositoryRoot, Path.GetFullPath(path)) ||
            IsInsideReal(repository.RepositoryRoot, _paths.DataRoot))
        {
            throw new InvalidOperationException("Uygulama veri klasörü projenin içinde; çalışma kopyası proje klasörünün dışında oluşturulamıyor.");
        }
        if (Directory.Exists(path) || File.Exists(path))
        {
            throw new InvalidOperationException("Bu iş için çalışma kopyası klasörü zaten var.");
        }
        Directory.CreateDirectory(parent);

        var branch = await FreeBranchNameAsync(repository.RepositoryRoot, shortName, jobId, ct);
        var add = await _git.RunAsync(
            repository.RepositoryRoot,
            ["worktree", "add", "-b", branch, path, repository.HeadCommit],
            _options.CheckoutTimeout,
            ct);
        if (!add.Succeeded)
        {
            if (Directory.Exists(path)) await RemoveWorktreeAsync(repository.RepositoryRoot, path, CancellationToken.None);
            throw new InvalidOperationException("Çalışma kopyası oluşturulamadı: " + add.StandardError.Trim());
        }
        var gitDir = await _integrity.ReadNewAsync(repository.RepositoryRoot, path, ct);
        return new WorktreeCreation(path, branch, repository.HeadCommit, gitDir);
    }

    public async Task<string> CommitAllAsync(JobWorktree worktree, string message, CancellationToken ct = default)
    {
        EnsureOurs(worktree.WorktreePath);
        await _integrity.VerifyAsync(worktree, ct);
        var env = WorktreeIntegrity.Environment(worktree);
        var cwd = worktree.WorktreePath;

        var keys = await _attributes.ConfigurationKeysAsync(cwd, env, ct);
        GitAttributesReader.EnsureReadable(Path.Combine(worktree.GitDir, "info", "attributes"), "info/attributes");
        if (await _integrity.CommonDirAsync(worktree.RepositoryRoot, ct) is { } common)
        {
            GitAttributesReader.EnsureReadable(Path.Combine(common, "info", "attributes"), ".git/info/attributes");
        }
        var assignments = GitAttributesReader.FromWorkingTree(cwd);
        var problem = await GitAttributesGuard.FindProblemAsync(
            assignments, keys, file => _attributes.ReadBlobAsync(worktree.RepositoryRoot, worktree.BaseCommit, file, ct));
        // Second opinion from Git itself, for every file that would be committed (listing files runs no filter).
        var files = await _git.RunAsync(cwd, ["ls-files", "-z", "--cached", "--others", "--exclude-standard"], null, env, null, ct);
        if (!files.Succeeded) throw new InvalidOperationException("Dosyalar listelenemedi: " + files.StandardError.Trim());
        problem ??= await _checkAttr.FindProblemAsync(cwd, env, files.NulSeparated, null, worktree.BaseCommit, keys, ct);
        if (problem is not null) throw new WorktreeSafetyException(problem, tampered: false);
        var neutralize = GitAttributesGuard.NeutralizingConfiguration(assignments, keys);

        await _integrity.VerifyAsync(worktree, ct);
        var add = await _git.RunAsync(cwd, ["add", "-A", "--", "."], null, env, neutralize, ct);
        if (!add.Succeeded) throw new InvalidOperationException("Değişiklikler hazırlanamadı: " + add.StandardError.Trim());

        var staged = await _git.RunAsync(cwd, ["diff", "--cached", "--quiet", "--no-ext-diff", "--no-textconv"], null, env, neutralize, ct);
        if (staged.ExitCode == 1)
        {
            var identity = await IdentityArgumentsAsync(cwd, env, ct);
            using var messageFile = _git.Message(message);
            var commit = await _git.RunAsync(cwd, ["commit", "--no-verify", "-q", "-F", messageFile.Path], null, env, [.. neutralize, .. identity], ct);
            if (!commit.Succeeded) throw new InvalidOperationException("Değişiklikler commit edilemedi: " + commit.StandardError.Trim());
        }

        var tip = await _git.RunAsync(cwd, ["rev-parse", "--verify", "HEAD^{commit}"], null, env, null, ct);
        if (!tip.Succeeded) throw new InvalidOperationException("Dalın ucu okunamadı: " + tip.StandardError.Trim());
        // The agent may have committed by itself from its terminal: what is in the branch is checked as well.
        if (await FindUnsafeAttributesAsync(worktree.RepositoryRoot, worktree.BaseCommit, tip.Trimmed, ct) is { } committed)
        {
            throw new WorktreeSafetyException(committed, tampered: false);
        }
        return tip.Trimmed;
    }

    public async Task<string?> FindUnsafeAttributesAsync(string repositoryRoot, string baseCommit, string commit, CancellationToken ct = default)
    {
        try
        {
            var keys = await _attributes.ConfigurationKeysAsync(repositoryRoot, null, ct);
            var assignments = await _attributes.FromCommitAsync(repositoryRoot, commit, ct);
            var problem = await GitAttributesGuard.FindProblemAsync(
                assignments, keys, file => _attributes.ReadBlobAsync(repositoryRoot, baseCommit, file, ct));
            if (problem is not null) return problem;
            var tree = await _git.RunAsync(repositoryRoot, ["ls-tree", "-r", "-z", "--name-only", "--full-tree", commit], ct);
            if (!tree.Succeeded) return "Commit okunamadı: " + tree.StandardError.Trim();
            return await _checkAttr.FindProblemAsync(repositoryRoot, null, tree.NulSeparated, commit, baseCommit, keys, ct);
        }
        catch (WorktreeSafetyException ex)
        {
            return ex.Message;
        }
    }

    public Task<IReadOnlyList<JobFileChange>> GetChangesAsync(string repositoryRoot, string baseCommit, string tipCommit, CancellationToken ct = default) =>
        _diffs.GetChangesAsync(repositoryRoot, baseCommit, tipCommit, ct);

    public Task<JobFileVersions> GetFileVersionsAsync(string repositoryRoot, string baseCommit, string tipCommit, string path, CancellationToken ct = default) =>
        _diffs.GetFileVersionsAsync(repositoryRoot, baseCommit, tipCommit, path, ct);

    public Task<JobMergeResult> MergeAsync(string rootPath, string branchName, string expectedTip, bool squash, string message, CancellationToken ct = default) =>
        _merger.MergeAsync(rootPath, branchName, expectedTip, squash, message, ct);

    public async Task<string?> RemoveWorktreeAsync(string repositoryRoot, string worktreePath, CancellationToken ct = default)
    {
        EnsureOurs(worktreePath);
        string? error = null;
        if (Directory.Exists(repositoryRoot))
        {
            var remove = await _git.RunAsync(repositoryRoot, ["worktree", "remove", "--force", worktreePath], _options.CheckoutTimeout, ct);
            if (!remove.Succeeded) error = remove.StandardError.Trim();
        }
        // Whatever Git left behind (ignored build output, a folder Git did not know) is ours to delete.
        if (Directory.Exists(worktreePath) && !DeleteDirectory(worktreePath))
        {
            return error ?? "Çalışma kopyası klasörü silinemedi.";
        }
        return Directory.Exists(worktreePath) ? error : null;
    }

    public async Task<string?> DeleteBranchAsync(string repositoryRoot, string branchName, CancellationToken ct = default)
    {
        if (!WorktreeNames.IsOurs(branchName)) return "Yalnızca EsCode'un oluşturduğu dallar silinebilir.";
        var exists = await _git.RunAsync(repositoryRoot, ["show-ref", "--verify", "--quiet", "refs/heads/" + branchName], ct);
        if (exists.ExitCode == 1) return null;
        var delete = await _git.RunAsync(repositoryRoot, ["branch", "-D", "--", branchName], ct);
        return delete.Succeeded ? null : delete.StandardError.Trim();
    }

    public async Task<int> RemoveOrphansAsync(
        IReadOnlyCollection<string> ownedWorktreePaths,
        IReadOnlyCollection<string> knownRepositoryRoots,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(WorktreesDirectory)) return 0;
        var owned = ownedWorktreePaths.Select(Normalize).ToHashSet(PathComparer);
        var commonDirs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var root in knownRepositoryRoots.Where(Directory.Exists).Distinct(PathComparer))
        {
            if (await _integrity.CommonDirAsync(root, ct) is { } common) commonDirs[Path.TrimEndingDirectorySeparator(common)] = root;
        }

        int removed = 0;
        foreach (var repoDir in Directory.EnumerateDirectories(WorktreesDirectory))
        {
            foreach (var dir in Directory.EnumerateDirectories(repoDir))
            {
                if (owned.Contains(Normalize(dir))) continue;
                // Git is asked to drop the worktree's entry only from a known repository, run from that repository:
                // the folder's own ".git" pointer is never followed.
                if (KnownRepositoryOf(dir, commonDirs) is { } repositoryRoot)
                {
                    await _git.RunAsync(repositoryRoot, ["worktree", "remove", "--force", dir], _options.CheckoutTimeout, ct);
                }
                if (!Directory.Exists(dir) || DeleteDirectory(dir)) removed++;
            }
            if (!Directory.EnumerateFileSystemEntries(repoDir).Any()) DeleteDirectory(repoDir);
        }
        return removed;
    }

    private static string? KnownRepositoryOf(string worktreeDir, Dictionary<string, string> commonDirs)
    {
        try
        {
            var gitDir = WorkspacePathGuard.ResolveRealPath(WorktreeIntegrity.ReadPointer(worktreeDir));
            var parent = gitDir is null ? null : Path.GetDirectoryName(gitDir);
            if (parent is null || Path.GetFileName(parent) != "worktrees") return null;
            return commonDirs.GetValueOrDefault(Path.GetDirectoryName(parent)!);
        }
        catch (WorktreeSafetyException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>True when the path is one of our worktree folders (or below one).</summary>
    public bool IsOurWorktreePath(string path)
    {
        var real = WorkspacePathGuard.ResolveRealPath(path) ?? Path.GetFullPath(path);
        var ours = WorkspacePathGuard.ResolveRealPath(WorktreesDirectory) ?? Path.GetFullPath(WorktreesDirectory);
        return WorkspacePathGuard.IsInside(ours, real) && !PathComparer.Equals(Normalize(ours), Normalize(real));
    }

    private void EnsureOurs(string worktreePath)
    {
        if (!IsOurWorktreePath(worktreePath))
        {
            throw new InvalidOperationException("Bu klasör EsCode'un bir çalışma kopyası değil; dokunulmadı.");
        }
    }

    private async Task<string> FreeBranchNameAsync(string repositoryRoot, string shortName, string jobId, CancellationToken ct)
    {
        for (int extra = 0; extra <= 24; extra += 4)
        {
            var candidate = WorktreeNames.Branch(shortName, jobId, extra);
            var valid = await _git.RunAsync(repositoryRoot, ["check-ref-format", "--branch", candidate], ct);
            if (!valid.Succeeded) candidate = WorktreeNames.Branch("is", jobId, extra);
            var exists = await _git.RunAsync(repositoryRoot, ["show-ref", "--verify", "--quiet", "refs/heads/" + candidate], ct);
            if (exists.ExitCode == 1) return candidate;
        }
        throw new InvalidOperationException("Boş bir dal adı bulunamadı.");
    }

    private async Task<List<string>> IdentityArgumentsAsync(string cwd, Dictionary<string, string> env, CancellationToken ct)
    {
        var name = await _git.RunAsync(cwd, ["config", "--get", "user.name"], null, env, null, ct);
        var email = await _git.RunAsync(cwd, ["config", "--get", "user.email"], null, env, null, ct);
        var settings = new List<string>();
        if (!name.Succeeded || name.Trimmed.Length == 0) settings.Add("user.name=EsCode");
        if (!email.Succeeded || email.Trimmed.Length == 0) settings.Add("user.email=escode@localhost.invalid");
        return settings;
    }

    private static bool IsInsideReal(string root, string path)
    {
        var realPath = WorkspacePathGuard.ResolveRealPath(path) ?? Path.GetFullPath(path);
        return WorkspacePathGuard.IsInside(root, realPath);
    }

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(WorkspacePathGuard.ResolveRealPath(path) ?? Path.GetFullPath(path));

    private static bool DeleteDirectory(string path)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
