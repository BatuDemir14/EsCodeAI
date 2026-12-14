using EsCode.Application.Models;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Applies a job's reviewed commit to the user's current branch, only on an explicit user action. It refuses when the
/// working tree has uncommitted changes to tracked files (nothing is stashed or overwritten), when HEAD is detached,
/// when a merge or rebase is in progress, when the branch moved since it was reviewed or when the commit's
/// <c>.gitattributes</c> name drivers the user does not define. The reviewed commit id is merged, never the branch
/// name, and the result is checked against it afterwards. A conflict is aborted at once and the conflicting files are
/// reported, so the repository is left exactly as it was.
/// </summary>
public sealed class GitJobMerger
{
    private readonly WorktreeGitRunner _git;
    private readonly GitWorktreeService _worktrees;
    private readonly GitAttributesReader _attributes;

    public GitJobMerger(WorktreeGitRunner git, GitWorktreeService worktrees, GitAttributesReader attributes)
    {
        _git = git;
        _worktrees = worktrees;
        _attributes = attributes;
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
        var reviewed = await _git.RunAsync(cwd, ["rev-parse", "--verify", "--quiet", expectedTip + "^{commit}"], ct);
        if (!tip.Succeeded || !reviewed.Succeeded) return JobMergeResult.Refused("İşin dalı ya da incelenen commit bulunamadı.");
        if (!string.Equals(tip.Trimmed, reviewed.Trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return JobMergeResult.Refused("İşin dalı incelemeden sonra değişmiş; değişiklikleri yeniden inceleyin.");
        }
        var commit = reviewed.Trimmed;

        var head = (await _git.RunAsync(cwd, ["rev-parse", "HEAD"], ct)).Trimmed;
        var baseOfMerge = await _git.RunAsync(cwd, ["merge-base", head, commit], ct);
        if (await _worktrees.FindUnsafeAttributesAsync(cwd, baseOfMerge.Succeeded ? baseOfMerge.Trimmed : head, commit, ct) is { } unsafeAttributes)
        {
            return JobMergeResult.Refused(unsafeAttributes);
        }

        // The tree Git will produce, computed without touching anything; the result is checked against it.
        var expectedTree = await _git.RunAsync(cwd, ["merge-tree", "--write-tree", "--no-messages", head, commit], ct);

        using var messageFile = _git.Message(message);
        var merge = squash
            ? await _git.RunAsync(cwd, ["merge", "--squash", "--no-verify", commit], ct)
            : await _git.RunAsync(cwd, ["merge", "--no-ff", "--no-verify", "--no-edit", "-F", messageFile.Path, commit], ct);
        if (!merge.Succeeded) return await AbortAsync(cwd, squash, merge, ct);

        if (squash)
        {
            var staged = await _git.RunAsync(cwd, ["diff", "--cached", "--quiet", "--no-ext-diff"], ct);
            if (staged.ExitCode == 0)
            {
                await RestoreAsync(cwd, head);
                return JobMergeResult.Refused("Uygulanacak değişiklik yok.");
            }
            var written = await _git.RunAsync(cwd, ["write-tree"], ct);
            if (!expectedTree.Succeeded || written.Trimmed != FirstLine(expectedTree.Trimmed))
            {
                await RestoreAsync(cwd, head);
                return JobMergeResult.Refused("Birleştirme sonucu incelenen commit ile uyuşmadı; geri alındı.");
            }
            var committed = await _git.RunAsync(cwd, ["commit", "--no-verify", "-q", "-F", messageFile.Path], ct);
            if (!committed.Succeeded)
            {
                await RestoreAsync(cwd, head);
                return JobMergeResult.Refused("Birleştirme commit'i oluşturulamadı; hiçbir şey değiştirilmedi: " + committed.StandardError.Trim());
            }
        }
        else
        {
            var parents = await _git.RunAsync(cwd, ["rev-parse", "HEAD^1", "HEAD^2", "HEAD^{tree}"], ct);
            var lines = parents.Trimmed.Split('\n');
            if (!parents.Succeeded || lines.Length != 3 || lines[0] != head || lines[1] != commit ||
                !expectedTree.Succeeded || lines[2] != FirstLine(expectedTree.Trimmed))
            {
                await RestoreAsync(cwd, head);
                return JobMergeResult.Refused("Birleştirme sonucu incelenen commit ile uyuşmadı; geri alındı.");
            }
        }

        var newHead = await _git.RunAsync(cwd, ["rev-parse", "HEAD"], ct);
        return new JobMergeResult(true, $"Değişiklikler '{repository.CurrentBranch}' dalına uygulandı.", [], newHead.Trimmed);
    }

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();

    /// <summary>Puts the branch, index and the files the merge touched back to <paramref name="head"/> (the tree was clean before).</summary>
    private Task<WorktreeGitResult> RestoreAsync(string cwd, string head) =>
        _git.RunAsync(cwd, ["reset", "--merge", head], CancellationToken.None);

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
