using System.Text;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Reads a job's changes between two commits for review. External diff drivers and text conversion filters from the
/// repository configuration are never run (<c>--no-ext-diff --no-textconv</c>; file versions are read as raw objects).
/// </summary>
public sealed class GitJobDiffReader
{
    private readonly WorktreeGitRunner _git;
    private readonly WorktreeOptions _options;

    public GitJobDiffReader(WorktreeGitRunner git, WorktreeOptions options)
    {
        _git = git;
        _options = options;
    }

    public async Task<IReadOnlyList<JobFileChange>> GetChangesAsync(string repositoryRoot, string baseCommit, string tipCommit, CancellationToken ct)
    {
        string[] common = ["diff", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "-z"];
        var status = await _git.RunAsync(repositoryRoot, [.. common, "--name-status", baseCommit, tipCommit, "--"], ct);
        var numbers = await _git.RunAsync(repositoryRoot, [.. common, "--numstat", baseCommit, tipCommit, "--"], ct);
        if (!status.Succeeded || !numbers.Succeeded)
        {
            throw new InvalidOperationException("Değişiklikler okunamadı: " + (status.StandardError + numbers.StandardError).Trim());
        }

        var counts = new Dictionary<string, (int Added, int Removed, bool Binary)>(StringComparer.Ordinal);
        foreach (var entry in numbers.NulSeparated)
        {
            var parts = entry.Split('\t', 3);
            if (parts.Length < 3) continue;
            var binary = parts[0] == "-";
            counts[parts[2]] = (binary ? 0 : ParseInt(parts[0]), binary ? 0 : ParseInt(parts[1]), binary);
        }

        var changes = new List<JobFileChange>();
        var fields = status.NulSeparated;
        for (int i = 0; i + 1 < fields.Length; i += 2)
        {
            var path = fields[i + 1];
            var (added, removed, binary) = counts.GetValueOrDefault(path);
            changes.Add(new JobFileChange(path, fields[i][..1], added, removed, binary));
        }
        return changes;
    }

    public async Task<JobFileVersions> GetFileVersionsAsync(string repositoryRoot, string baseCommit, string tipCommit, string path, CancellationToken ct)
    {
        if (!IsSafeRelativePath(path)) throw new ArgumentException("Geçersiz dosya yolu.");
        var (original, originalTooLarge) = await ReadAsync(repositoryRoot, baseCommit, path, ct);
        var (modified, modifiedTooLarge) = await ReadAsync(repositoryRoot, tipCommit, path, ct);
        return new JobFileVersions(path, original, modified, originalTooLarge || modifiedTooLarge);
    }

    /// <summary>A repository-relative path with <c>/</c> separators, no <c>..</c> segment and no leading separator.</summary>
    public static bool IsSafeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0') || path.Contains('\\') ||
            path.StartsWith('/') || path.StartsWith(':') || Path.IsPathRooted(path))
        {
            return false;
        }
        return path.Split('/').All(segment => segment.Length > 0 && segment != "." && segment != "..");
    }

    private async Task<(string? Content, bool TooLarge)> ReadAsync(string repositoryRoot, string commit, string path, CancellationToken ct)
    {
        var spec = $"{commit}:{path}";
        var size = await _git.RunAsync(repositoryRoot, ["cat-file", "-s", spec], ct);
        if (!size.Succeeded) return (null, false);
        if (long.TryParse(size.Trimmed, out var bytes) && bytes > _options.MaxReviewFileBytes) return (null, true);

        var blob = await _git.RunAsync(repositoryRoot, ["cat-file", "blob", spec], ct);
        return blob.Succeeded ? (new UTF8Encoding(false).GetString(blob.StandardOutput), false) : (null, false);
    }

    private static int ParseInt(string text) => int.TryParse(text, out var value) ? value : 0;
}
