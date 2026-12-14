using System.Text;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Reads attribute sources for <see cref="GitAttributesGuard"/>, failing closed: a <c>.gitattributes</c> (at any depth)
/// or <c>info/attributes</c> that is a link, too large, unreadable or not valid UTF-8 refuses the commit or merge
/// instead of being skipped.
/// </summary>
public sealed class GitAttributesReader
{
    public const int MaxAttributesFileBytes = 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    private readonly WorktreeGitRunner _git;

    public GitAttributesReader(WorktreeGitRunner git)
    {
        _git = git;
    }

    /// <summary>Every <c>.gitattributes</c> below the folder (links are refused, not followed; <c>.git</c> entries are skipped).</summary>
    public static List<GitAttributeAssignment> FromWorkingTree(string root)
    {
        var result = new List<GitAttributeAssignment>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(dir).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw Refused(Path.GetRelativePath(root, dir), "okunamadı");
            }
            foreach (var entry in entries)
            {
                var name = Path.GetFileName(entry);
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                var info = new FileInfo(entry);
                var isLink = info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint);
                if (name.Equals(".gitattributes", StringComparison.OrdinalIgnoreCase))
                {
                    var relative = Path.GetRelativePath(root, entry).Replace('\\', '/');
                    if (isLink || Directory.Exists(entry)) throw Refused(relative, "bir bağlantı ya da klasör");
                    result.AddRange(GitAttributesGuard.Parse(relative, ReadFile(entry, relative)));
                }
                else if (!isLink && Directory.Exists(entry))
                {
                    pending.Push(entry);
                }
            }
        }
        return result;
    }

    /// <summary>Checks that an <c>info/attributes</c> file (the user's own) is a plain, readable, UTF-8 file of sensible size.</summary>
    public static void EnsureReadable(string path, string display)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        var info = new FileInfo(path);
        if (info.LinkTarget is not null || Directory.Exists(path)) throw Refused(display, "bir bağlantı ya da klasör");
        ReadFile(path, display);
    }

    public async Task<List<GitAttributeAssignment>> FromCommitAsync(string repositoryRoot, string commit, CancellationToken ct)
    {
        var tree = await _git.RunAsync(repositoryRoot, ["ls-tree", "-r", "-z", "--full-tree", commit], ct);
        if (!tree.Succeeded) throw new WorktreeSafetyException("Commit okunamadı: " + tree.StandardError.Trim(), tampered: false);
        var result = new List<GitAttributeAssignment>();
        foreach (var entry in tree.NulSeparated)
        {
            var tab = entry.IndexOf('\t');
            if (tab < 0) continue;
            var path = entry[(tab + 1)..];
            if (!path.Split('/')[^1].Equals(".gitattributes", StringComparison.OrdinalIgnoreCase)) continue;
            if (!entry.StartsWith("100644 blob ", StringComparison.Ordinal) && !entry.StartsWith("100755 blob ", StringComparison.Ordinal))
            {
                throw Refused(path, "bir bağlantı ya da normal olmayan bir kayıt");
            }
            var content = await ReadBlobAsync(repositoryRoot, commit, path, ct)
                          ?? throw Refused(path, "okunamadı");
            result.AddRange(GitAttributesGuard.Parse(path, content));
        }
        return result;
    }

    /// <summary>A file at a commit; null when it does not exist there. Throws when it is too large or not UTF-8.</summary>
    public async Task<string?> ReadBlobAsync(string repositoryRoot, string commit, string path, CancellationToken ct)
    {
        var size = await _git.RunAsync(repositoryRoot, ["cat-file", "-s", $"{commit}:{path}"], ct);
        if (!size.Succeeded) return null;
        if (!long.TryParse(size.Trimmed, out var bytes) || bytes > MaxAttributesFileBytes) throw Refused(path, "çok büyük");
        var blob = await _git.RunAsync(repositoryRoot, ["cat-file", "blob", $"{commit}:{path}"], ct);
        if (!blob.Succeeded) throw Refused(path, "okunamadı");
        return Decode(blob.StandardOutput, path);
    }

    /// <summary>Names of every configuration key Git sees there (<c>filter.lfs.clean</c>, …).</summary>
    public async Task<IReadOnlySet<string>> ConfigurationKeysAsync(string cwd, IReadOnlyDictionary<string, string>? env, CancellationToken ct)
    {
        var list = await _git.RunAsync(cwd, ["config", "--list", "--name-only", "-z"], null, env, null, ct);
        return list.Succeeded ? list.NulSeparated.Select(k => k.Trim()).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
    }

    private static string ReadFile(string path, string display)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxAttributesFileBytes) throw Refused(display, "çok büyük");
            return Decode(File.ReadAllBytes(path), display);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Refused(display, "okunamadı");
        }
    }

    private static string Decode(byte[] bytes, string display)
    {
        if (bytes.Length > MaxAttributesFileBytes) throw Refused(display, "çok büyük");
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw Refused(display, "geçerli UTF-8 değil");
        }
    }

    private static WorktreeSafetyException Refused(string file, string why) => new(
        $"{file} {why}; güvenlik için denetlenemeyen öznitelik dosyası kabul edilmez. İşin değişiklikleri commit edilmedi ve uygulanamaz.",
        tampered: false);
}
