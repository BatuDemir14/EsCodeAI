namespace EsCode.Infrastructure.Git;

/// <summary>Reads the branch and the tracking counters of a <c>git status -b</c> header, e.g. <c>main...origin/main [ahead 2, behind 1]</c>.</summary>
internal static class GitBranchHeader
{
    private static readonly string[] UnbornPrefixes = ["No commits yet on ", "Initial commit on "];

    /// <summary>
    /// The local branch: <c>main...origin/main [ahead 1]</c> and <c>main</c> give <c>main</c>; a repository
    /// without commits (<c>No commits yet on main</c>) gives its unborn branch.
    /// </summary>
    public static string BranchName(string header)
    {
        foreach (var prefix in UnbornPrefixes)
        {
            if (header.StartsWith(prefix, StringComparison.Ordinal))
            {
                header = header[prefix.Length..];
                break;
            }
        }

        var dotIdx = header.IndexOf("...", StringComparison.Ordinal);
        return dotIdx > 0 ? header[..dotIdx] : header.Split(' ')[0];
    }

    /// <summary>The number after <paramref name="word"/> inside the trailing <c>[...]</c>; 0 when it is not there.</summary>
    public static int Count(string header, string word)
    {
        var open = header.LastIndexOf('[');
        var close = header.LastIndexOf(']');
        if (open < 0 || close < open) return 0;

        foreach (var part in header[(open + 1)..close].Split(',', StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith(word + " ", StringComparison.Ordinal) && int.TryParse(part[(word.Length + 1)..], out var count))
            {
                return count;
            }
        }
        return 0;
    }
}
