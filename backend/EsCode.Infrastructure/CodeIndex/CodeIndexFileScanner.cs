using EsCode.Application.Services.Rules;
using EsCode.Infrastructure.Workspace;

namespace EsCode.Infrastructure.CodeIndex;

/// <summary>
/// Decides which files of a workspace root are indexed. Left out: anything matched by a <c>.gitignore</c>
/// (the root one and nested ones) or by the configured ignored directories, <c>.git</c>, <c>.env*</c> files,
/// files over 1 MB and binary files. Symbolic links and other reparse points are never followed, so nothing
/// outside the root can be reached.
/// </summary>
internal sealed class CodeIndexFileScanner
{
    public const long MaxFileBytes = 1024 * 1024;
    public const int MaxFiles = 200_000;

    private const int MaxDepth = 64;
    private const int BinaryProbeBytes = 8000;

    private readonly string _realRoot;
    private readonly string[] _ignoredDirectories;

    /// <param name="realRoot">The root with symbolic links resolved (see <see cref="WorkspacePathGuard"/>).</param>
    public CodeIndexFileScanner(string realRoot, IEnumerable<string> ignoredDirectories)
    {
        _realRoot = realRoot;
        _ignoredDirectories = [.. ignoredDirectories.Append(".git").Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>All qualifying files, in a stable order. Binary content is checked later, when the file is read.</summary>
    public List<ScannedFile> Scan(CancellationToken ct)
    {
        var result = new List<ScannedFile>();
        var pending = new Stack<(DirectoryInfo Directory, string Relative, int Depth, List<(string Base, GitIgnoreMatcher Matcher)> Matchers)>();
        pending.Push((new DirectoryInfo(_realRoot), string.Empty, 0, WithMatcher([], _realRoot, string.Empty, _ignoredDirectories)));

        while (pending.Count > 0 && result.Count < MaxFiles)
        {
            ct.ThrowIfCancellationRequested();
            var (directory, relative, depth, matchers) = pending.Pop();

            FileSystemInfo[] entries;
            try
            {
                entries = directory.GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            Array.Sort(entries, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
            // Reverse order on the stack keeps the overall traversal sorted.
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (IsLink(entry) || entry is not DirectoryInfo sub || depth >= MaxDepth) continue;

                var subRelative = relative.Length == 0 ? sub.Name : relative + "/" + sub.Name;
                if (IsIgnored(matchers, subRelative, isDirectory: true)) continue;
                pending.Push((sub, subRelative, depth + 1, WithMatcher(matchers, sub.FullName, subRelative, [])));
            }

            foreach (var entry in entries)
            {
                if (entry is not FileInfo file || IsLink(entry)) continue;

                var fileRelative = relative.Length == 0 ? file.Name : relative + "/" + file.Name;
                if (!QualifiesByName(file.Name) || IsIgnored(matchers, fileRelative, isDirectory: false)) continue;

                long size;
                long modified;
                try
                {
                    size = file.Length;
                    modified = file.LastWriteTimeUtc.Ticks;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if (size > MaxFileBytes) continue;
                result.Add(new ScannedFile(fileRelative, file.FullName, size, modified));
                if (result.Count >= MaxFiles) break;
            }
        }

        return result;
    }

    /// <summary>The same decision for a single path; null when the file is gone or does not qualify.</summary>
    public ScannedFile? Probe(string relativePath)
    {
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Length > MaxDepth || segments.Any(s => s is "." or "..")) return null;

        var matchers = WithMatcher([], _realRoot, string.Empty, _ignoredDirectories);
        var current = _realRoot;
        var relative = string.Empty;
        for (int i = 0; i < segments.Length; i++)
        {
            bool last = i == segments.Length - 1;
            current = Path.Combine(current, segments[i]);
            relative = relative.Length == 0 ? segments[i] : relative + "/" + segments[i];

            FileSystemInfo info = last ? new FileInfo(current) : new DirectoryInfo(current);
            try
            {
                if (!info.Exists || IsLink(info)) return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            if (IsIgnored(matchers, relative, isDirectory: !last)) return null;
            if (!last)
            {
                matchers = WithMatcher(matchers, current, relative, []);
                continue;
            }

            var file = (FileInfo)info;
            if (!QualifiesByName(file.Name) || file.Length > MaxFileBytes) return null;

            // Belt and braces: the resolved path must still be inside the resolved root.
            var real = WorkspacePathGuard.ResolveRealPath(file.FullName);
            if (real is null || !WorkspacePathGuard.IsInside(_realRoot, real)) return null;
            return new ScannedFile(relative, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks);
        }

        return null;
    }

    /// <summary>True when the first bytes contain a NUL, which text files do not.</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> content)
    {
        var probe = content.Length > BinaryProbeBytes ? content[..BinaryProbeBytes] : content;
        return probe.IndexOf((byte)0) >= 0;
    }

    private static bool QualifiesByName(string fileName) =>
        !fileName.StartsWith(".env", StringComparison.OrdinalIgnoreCase);

    private static bool IsLink(FileSystemInfo entry) =>
        (entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null;

    private static bool IsIgnored(List<(string Base, GitIgnoreMatcher Matcher)> matchers, string relative, bool isDirectory)
    {
        foreach (var (basePath, matcher) in matchers)
        {
            var local = basePath.Length == 0 ? relative : relative[(basePath.Length + 1)..];
            if (matcher.IsIgnored(local, isDirectory)) return true;
        }

        return false;
    }

    /// <summary>Adds the directory's own <c>.gitignore</c> (when it has one) to the rules inherited from its parents.</summary>
    private static List<(string Base, GitIgnoreMatcher Matcher)> WithMatcher(
        List<(string Base, GitIgnoreMatcher Matcher)> inherited,
        string directory,
        string relative,
        IEnumerable<string> ignoredDirectories)
    {
        bool isRoot = relative.Length == 0;
        if (!isRoot && !File.Exists(Path.Combine(directory, ".gitignore"))) return inherited;
        return [.. inherited, (relative, GitIgnoreMatcher.Load(directory, ignoredDirectories))];
    }
}
