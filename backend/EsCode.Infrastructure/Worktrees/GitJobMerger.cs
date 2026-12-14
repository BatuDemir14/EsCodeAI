using EsCode.Application.Models;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Applies a job branch to the user's current branch, only on an explicit user action. It refuses when the working
/// tree has uncommitted changes to tracked files (nothing is stashed or overwritten), when HEAD is detached, when a
/// merge or rebase is in progress or when the branch moved since it was reviewed. A conflict is aborted at once and
/// the conflicting files are reported, so the repository is left exactly as it was.
/// </summary>
public sealed class GitJobMerger
{
    private readonly WorktreeGitRunner _git;
    private readonly GitWorktreeService _worktrees;

    public GitJobMerger(WorktreeGitRunner git, GitWorktreeService worktrees)
    {
        _git = git;
        _worktrees = worktrees;
    }

    public async Task<JobMergeResult> MergeAsync(string rootPath, string branchName, string expectedTip, bool squash, string message, CancellationToken ct)
    {
        var repository = await _worktrees.InspectAsync(rootPath, ct);
        if (!repository.IsAvailable) return JobMergeResult.Refused(repository.Reason ?? "Depo kullanılamıyor.");
        if (repository.CurrentBranch is null)
        {
            return JobMergeResult.Refused("HEAD bir dala bağlı değil (detached); önce bir dala geçin.");
        }
        var cwd = repository.RepositoryRoot;

        var dirty = await _git.RunAsync(cwd, ["status", "--porcelain=v1", "-z", "--untracked-files=no", "--ignore-submodules=none"], ct);
        if (!dirty.Succeeded) return JobMergeResult.Refused("Çalışma klasörünün durumu okunamadı: " + dirty.StandardError.Trim());
        if (dirty.Text.Length > 0)
        {
            return JobMergeResult.Refused(
                "Çalışma klasörünüzde commit edilmemiş değişiklikler var. Değişiklikleriniz korunmak için uygulanmadı; " +
                "önce commit edin ya da kendiniz bir kenara alın.");
        }

        var tip = await _git.RunAsync(cwd, ["rev-parse", "--verify", "--quiet", "refs/heads/" + branchName], ct);
        if (!tip.Succeeded) return JobMergeResult.Refused("İşin dalı bulunamadı.");
        if (!string.Equals(tip.Trimmed, expectedTip, StringComparison.OrdinalIgnoreCase))
        {
            return JobMergeResult.Refused("İşin dalı incelemeden sonra değişmiş; değişiklikleri yeniden inceleyin.");
        }

        var merge = squash
            ? await _git.RunAsync(cwd, ["merge", "--squash", "--no-verify", branchName], ct)
            : await _git.RunAsync(cwd, ["merge", "--no-ff", "--no-verify", "--no-edit", "-m", message, branchName], ct);
        if (!merge.Succeeded) return await AbortAsync(cwd, squash, merge, ct);

        if (squash)
        {
            var staged = await _git.RunAsync(cwd, ["diff", "--cached", "--quiet"], ct);
            if (staged.ExitCode == 0) return JobMergeResult.Refused("Uygulanacak değişiklik yok.");
            var commit = await _git.RunAsync(cwd, ["commit", "--no-verify", "-q", "-m", message], ct);
            if (!commit.Succeeded)
            {
                await _git.RunAsync(cwd, ["reset", "--merge"], CancellationToken.None);
                return JobMergeResult.Refused("Birleştirme commit'i oluşturulamadı; hiçbir şey değiştirilmedi: " + commit.StandardError.Trim());
            }
        }

        var head = await _git.RunAsync(cwd, ["rev-parse", "HEAD"], ct);
        return new JobMergeResult(true, $"Değişiklikler '{repository.CurrentBranch}' dalına uygulandı.", [], head.Trimmed);
    }

    private async Task<JobMergeResult> AbortAsync(string cwd, bool squash, WorktreeGitResult merge, CancellationToken ct)
    {
        var unmerged = await _git.RunAsync(cwd, ["diff", "--name-only", "--diff-filter=U", "-z"], CancellationToken.None);
        var conflicts = unmerged.Succeeded ? unmerged.NulSeparated.Distinct(StringComparer.Ordinal).ToList() : [];

        // A squash merge leaves no MERGE_HEAD, so "merge --abort" does not apply; "reset --merge" undoes it the same way.
        var abort = squash
            ? await _git.RunAsync(cwd, ["reset", "--merge"], CancellationToken.None)
            : await _git.RunAsync(cwd, ["merge", "--abort"], CancellationToken.None);
        if (!abort.Succeeded && !squash)
        {
            await _git.RunAsync(cwd, ["reset", "--merge"], CancellationToken.None);
        }
        ct.ThrowIfCancellationRequested();

        if (conflicts.Count > 0)
        {
            return new JobMergeResult(
                false,
                "Çakışma var; birleştirme geri alındı ve çalışma klasörünüz değiştirilmedi.",
                conflicts);
        }
        var detail = (merge.StandardError + "\n" + merge.Text).Trim();
        return JobMergeResult.Refused("Değişiklikler uygulanamadı; çalışma klasörünüz değiştirilmedi. " + detail);
    }
}
