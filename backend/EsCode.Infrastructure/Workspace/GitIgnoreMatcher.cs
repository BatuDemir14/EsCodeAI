using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Workspace;

/// <summary>Decides which paths are hidden from the tree and the search index (.gitignore plus configured directories).</summary>
internal sealed class GitIgnoreMatcher
{
    private readonly HashSet<string> _ignoredSegments;
    private readonly List<Regex> _gitignorePatterns;

    private GitIgnoreMatcher(HashSet<string> ignoredSegments, List<Regex> gitignorePatterns)
    {
        _ignoredSegments = ignoredSegments;
        _gitignorePatterns = gitignorePatterns;
    }

    public static GitIgnoreMatcher Load(string workspaceRoot, IEnumerable<string> configuredIgnoredDirs)
    {
        var segments = new HashSet<string>(configuredIgnoredDirs, StringComparer.OrdinalIgnoreCase);
        var regexes = new List<Regex>();

        var gitignorePath = Path.Combine(workspaceRoot, ".gitignore");
        if (File.Exists(gitignorePath))
        {
            try
            {
                foreach (var raw in File.ReadAllLines(gitignorePath))
                {
                    var line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith('!'))
                        continue;

                    var clean = line.Replace('\\', '/').Trim('/');
                    if (string.IsNullOrEmpty(clean)) continue;

                    // Simple folder/file name without wildcards or slashes
                    if (!clean.Contains('/') && !clean.Contains('*') && !clean.Contains('?'))
                    {
                        segments.Add(clean);
                        continue;
                    }

                    var rxPattern = "^" + Regex.Escape(clean)
                        .Replace(@"\*\*", ".*")
                        .Replace(@"\*", "[^/]*")
                        .Replace(@"\?", "[^/]") + "(/.*)?$";
                    if (!line.StartsWith('/'))
                    {
                        rxPattern = "(^|/)" + Regex.Escape(clean)
                            .Replace(@"\*\*", ".*")
                            .Replace(@"\*", "[^/]*")
                            .Replace(@"\?", "[^/]") + "(/.*)?$";
                    }

                    regexes.Add(new Regex(rxPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled));
                }
            }
            catch
            {
                // Ignore malformed .gitignore lines
            }
        }

        return new GitIgnoreMatcher(segments, regexes);
    }

    public bool IsIgnored(string relativePath, bool isDirectory)
    {
        var normalized = relativePath.Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(normalized)) return false;

        foreach (var part in normalized.Split('/'))
        {
            if (_ignoredSegments.Contains(part)) return true;
        }

        foreach (var rx in _gitignorePatterns)
        {
            if (rx.IsMatch(normalized)) return true;
        }

        return false;
    }
}
