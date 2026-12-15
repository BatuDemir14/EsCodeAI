using System.Globalization;
using System.Text.RegularExpressions;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Git;

/// <summary>Parses <c>git stash list --format=%gd%x1f%gs%x1f%cr</c> and validates stash references.</summary>
internal static partial class GitStashListParser
{
    [GeneratedRegex(@"^stash@\{(0|[1-9][0-9]{0,5})\}$", RegexOptions.CultureInvariant)]
    private static partial Regex StashRef();

    /// <summary>True for <c>stash@{n}</c> only: nothing git could read as an option, a revision range or another ref.</summary>
    public static bool IsValidRef(string? value) => value is not null && StashRef().IsMatch(value);

    public static List<GitStashEntry> Parse(string output)
    {
        var entries = new List<GitStashEntry>();
        foreach (var line in output.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\u001f');
            if (parts.Length < 3) continue;
            var match = StashRef().Match(parts[0]);
            if (!match.Success) continue;

            var (branch, message) = SplitSubject(parts[1]);
            entries.Add(new GitStashEntry
            {
                Ref = parts[0],
                Index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                Branch = branch,
                Message = message,
                RelativeDate = parts[2].Trim()
            });
        }
        return entries;
    }

    /// <summary>"WIP on main: 1a2b3c msg" / "On main: msg" → ("main", msg). Branch names cannot contain ':'.</summary>
    private static (string Branch, string Message) SplitSubject(string subject)
    {
        foreach (var prefix in new[] { "WIP on ", "On " })
        {
            if (!subject.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var colon = subject.IndexOf(':', prefix.Length);
            if (colon < 0) break;
            return (subject[prefix.Length..colon], subject[(colon + 1)..].Trim());
        }
        return (string.Empty, subject.Trim());
    }
}
