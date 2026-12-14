using System.Text;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>Collects <c>.gitattributes</c> driver assignments from a worktree's files or a commit, and the configuration keys Git sees.</summary>
public sealed class GitAttributesReader
{
    private const int MaxAttributesFileBytes = 1024 * 1024;

    private readonly WorktreeGitRunner _git;

    public GitAttributesReader(WorktreeGitRunner git)
    {
        _git = git;
    }

    /// <summary>Every <c>.gitattributes</c> below the folder (links are not followed, <c>.git</c> is skipped).</summary>
    public static List<GitAttributeAssignment> FromWorkingTree(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        var result = new List<GitAttributeAssignment>();
        foreach (var file in Directory.EnumerateFiles(root, ".gitattributes", options))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(s => s.Equals(".git", StringComparison.OrdinalIgnoreCase))) continue;
            var info = new FileInfo(file);
            if (info.Length > MaxAttributesFileBytes) continue;
            result.AddRange(GitAttributesGuard.Parse(relative, File.ReadAllText(file)));
        }
        return result;
    }

    public async Task<List<GitAttributeAssignment>> FromCommitAsync(string repositoryRoot, string commit, CancellationToken ct)
    {
        var tree = await _git.RunAsync(repositoryRoot, ["ls-tree", "-r", "-z", "--name-only", commit], ct);
        if (!tree.Succeeded) throw new InvalidOperationException("Commit okunamadı: " + tree.StandardError.Trim());
        var result = new List<GitAttributeAssignment>();
        foreach (var path in tree.NulSeparated.Where(p => p.Split('/')[^1].Equals(".gitattributes", StringComparison.OrdinalIgnoreCase)))
        {
            if (await ReadBlobAsync(repositoryRoot, commit, path, ct) is { } content) result.AddRange(GitAttributesGuard.Parse(path, content));
        }
        return result;
    }

    public async Task<string?> ReadBlobAsync(string repositoryRoot, string commit, string path, CancellationToken ct)
    {
        var blob = await _git.RunAsync(repositoryRoot, ["cat-file", "blob", $"{commit}:{path}"], ct);
        return blob.Succeeded && blob.StandardOutput.Length <= MaxAttributesFileBytes
            ? new UTF8Encoding(false).GetString(blob.StandardOutput)
            : null;
    }

    /// <summary>Names of every configuration key Git sees there (<c>filter.lfs.clean</c>, …).</summary>
    public async Task<IReadOnlySet<string>> ConfigurationKeysAsync(string cwd, IReadOnlyDictionary<string, string>? env, CancellationToken ct)
    {
        var list = await _git.RunAsync(cwd, ["config", "--list", "--name-only", "-z"], null, env, null, ct);
        return list.Succeeded ? list.NulSeparated.Select(k => k.Trim()).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
    }
}
