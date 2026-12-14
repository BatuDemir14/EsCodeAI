namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Checks <c>.gitattributes</c> written in a job's worktree before anything of it is committed or merged. Attributes
/// can make Git run a configured program (<c>filter=</c> clean/smudge, <c>diff=</c> command/textconv, <c>merge=</c>
/// driver) or convert encodings. An assignment is accepted only when the user's own configuration defines that driver,
/// when it is one of Git's built-in drivers, or when the same line was already in that file at the job's base commit
/// (the user's own attributes). Anything else is refused with its file and line.
/// </summary>
public static class GitAttributesGuard
{
    private static readonly string[] Kinds = ["filter", "diff", "merge", "working-tree-encoding", "ident"];

    private static readonly HashSet<string> BuiltInMergeDrivers = new(StringComparer.Ordinal) { "text", "binary", "union" };

    private static readonly HashSet<string> BuiltInDiffDrivers = new(StringComparer.Ordinal)
    {
        "ada", "bash", "bibtex", "cpp", "csharp", "css", "dts", "elixir", "fortran", "fountain", "golang", "html",
        "java", "kotlin", "markdown", "matlab", "objc", "pascal", "perl", "php", "python", "ruby", "rust", "scheme", "tex"
    };

    public static bool IsBuiltInDiffDriver(string name) => BuiltInDiffDrivers.Contains(name);

    /// <summary>Every driver assignment in the file's text (macro definitions included).</summary>
    public static List<GitAttributeAssignment> Parse(string file, string content)
    {
        var result = new List<GitAttributeAssignment>();
        var lines = content.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            foreach (var token in text.Split((char[])[' ', '\t', '\r', '\f', '\v'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Equals("ident", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new GitAttributeAssignment(file, i + 1, "ident", string.Empty, text));
                    continue;
                }
                var equals = token.IndexOf('=');
                if (equals <= 0) continue;
                var kind = token[..equals].ToLowerInvariant();
                if (Kinds.Contains(kind)) result.Add(new GitAttributeAssignment(file, i + 1, kind, token[(equals + 1)..], text));
            }
        }
        return result;
    }

    /// <summary>The first assignment that is not allowed, described for the user; null when all are allowed.</summary>
    public static async Task<string?> FindProblemAsync(
        IEnumerable<GitAttributeAssignment> assignments,
        IReadOnlySet<string> configurationKeys,
        Func<string, Task<string?>> baseContent)
    {
        var baseLines = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var assignment in assignments)
        {
            if (IsDefinedOrBuiltIn(assignment, configurationKeys)) continue;
            if (!baseLines.TryGetValue(assignment.File, out var lines))
            {
                var text = await baseContent(assignment.File);
                lines = (text ?? string.Empty).Split('\n').Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
                baseLines[assignment.File] = lines;
            }
            if (lines.Contains(assignment.Text)) continue;
            return $"{assignment.File}:{assignment.Line} '{assignment.Kind}={assignment.Name}' atıyor; bu sürücü sizin Git " +
                   "yapılandırmanızda tanımlı değil. Güvenlik için işin değişiklikleri commit edilmedi ve uygulanamaz.";
        }
        return null;
    }

    /// <summary><c>-c</c> settings that switch off every named filter the configuration does not define (a second line of defence).</summary>
    public static List<string> NeutralizingConfiguration(IEnumerable<GitAttributeAssignment> assignments, IReadOnlySet<string> configurationKeys)
    {
        var settings = new List<string>();
        foreach (var name in assignments.Where(a => a.Kind == "filter").Select(a => a.Name).Distinct(StringComparer.Ordinal))
        {
            if (name.Length == 0 || HasSection(configurationKeys, "filter", name)) continue;
            settings.AddRange([$"filter.{name}.clean=", $"filter.{name}.smudge=", $"filter.{name}.process=", $"filter.{name}.required=false"]);
        }
        return settings;
    }

    private static bool IsDefinedOrBuiltIn(GitAttributeAssignment assignment, IReadOnlySet<string> keys) => assignment.Kind switch
    {
        "merge" => BuiltInMergeDrivers.Contains(assignment.Name) || HasSection(keys, "merge", assignment.Name),
        "diff" => BuiltInDiffDrivers.Contains(assignment.Name) || HasSection(keys, "diff", assignment.Name),
        "filter" => HasSection(keys, "filter", assignment.Name),
        _ => false
    };

    private static bool HasSection(IReadOnlySet<string> keys, string kind, string name) =>
        keys.Any(k => k.StartsWith($"{kind}.{name}.", StringComparison.Ordinal));
}
