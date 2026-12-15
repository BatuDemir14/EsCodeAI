using System.Text.RegularExpressions;
using EsCode.Application.Services.Guards;
using EsCode.Application.Services.Observability;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// The rules layer of Auto mode for terminal commands (issue #55), applied before any evaluator is asked. A command
/// is asked about, whatever the evaluator would say, when: a guard of issue #52 reported anything about it; it names a
/// path outside the workspace (absolute paths elsewhere, <c>~</c>, environment variables, <c>..</c> segments); it
/// touches files that typically hold secrets; or it would run code the agent wrote this turn
/// (<see cref="AgentWrittenCode"/>). Deliberately coarse: it can only make a command stricter.
/// </summary>
public static partial class AutoCommandRules
{
    [GeneratedRegex(@"[\s;&|<>()`]+")]
    private static partial Regex Separators();

    [GeneratedRegex(
        @"(^|[/\\])(\.ssh|\.aws|\.gnupg|\.kube|\.docker)([/\\]|$)|id_rsa|id_ed25519|\.npmrc|\.pypirc|\.netrc|\.git-credentials|" +
        @"credentials(\.json)?$|\.pem$|\.key$|\.p12$|\.pfx$|secrets?\.(json|ya?ml|toml)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretPath();

    [GeneratedRegex(@"^[A-Za-z]:[\\/]")]
    private static partial Regex DrivePath();

    [GeneratedRegex(@"[A-Za-z]:[\\/]")]
    private static partial Regex DriveAnywhere();

    private static readonly HashSet<string> NullDevices = new(StringComparer.OrdinalIgnoreCase) { "/dev/null", "nul", "$null" };

    /// <summary>The reason to ask, or null when the rules have nothing against the command.</summary>
    public static string? AskReason(
        CommandAssessment assessment,
        string command,
        IReadOnlyList<string> workspaceRoots,
        IReadOnlyList<string> writtenFiles,
        IReadOnlyList<string>? writtenCanonicalPaths = null)
    {
        if (assessment.Hits.Count > 0)
        {
            return $"Koruma kuralları bu komut hakkında bulgu bildirdi ({assessment.RuleCodes}); her kipte sorulur.";
        }

        var words = Separators().Split(command ?? string.Empty)
            .Select(w => w.Trim('\'', '"'))
            .Where(w => w.Length > 0)
            .SelectMany(Candidates)
            .Where(w => w.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (SecretRedactor.ReferencesEnvFile(command) || words.Any(w => SecretPath().IsMatch(w)))
        {
            return "Komut gizli bilgi içerebilecek bir dosyaya (.env, anahtar, kimlik bilgisi) dokunuyor.";
        }

        if (words.FirstOrDefault(w => IsOutside(w, workspaceRoots)) is { } outside)
        {
            return $"Komut çalışma alanı dışındaki bir yola başvuruyor ({outside}).";
        }

        return AgentWrittenCode.AskReason(command ?? string.Empty, writtenFiles, writtenCanonicalPaths);
    }

    /// <summary>
    /// The word itself and every value an option may carry, so a path hidden in an option is checked too (fail closed):
    /// <c>--out=/etc/x</c>, <c>-o/abs/path</c>, <c>-C../..</c>, <c>--prefix=..\x</c>, <c>/out:C:\x</c>, <c>-Dk=a,/etc</c>.
    /// Values are the option body, everything after each <c>=</c> and <c>:</c> (a drive letter's colon excepted, so
    /// <c>--out=C:\x</c> yields <c>C:\x</c>), everything after the letter of a short option, every drive-letter path inside
    /// a value, and the comma-separated parts of a value. Each is checked as a path; relative ones without <c>..</c> stay
    /// inside the working directory.
    /// </summary>
    private static IEnumerable<string> Candidates(string word)
    {
        yield return word;
        bool dashOption = word.StartsWith('-');
        bool slashOption = word.StartsWith('/') && word.IndexOf(':') > 1;
        string body = dashOption ? word.TrimStart('-') : slashOption ? word[1..] : word;
        var values = new List<string>();
        if (dashOption || slashOption) values.Add(body);
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] is '=' or ':' && !IsDriveColon(body, i)) values.Add(body[(i + 1)..]);
        }
        if (dashOption && !word.StartsWith("--", StringComparison.Ordinal) && body.Length > 1) values.Add(body[1..]);
        foreach (var value in values)
        {
            yield return value;
            // A drive letter anywhere in a value starts a candidate path (fooC:\x, a;C:/y).
            foreach (Match drive in DriveAnywhere().Matches(value)) yield return value[drive.Index..];
            if (!value.Contains(',')) continue;
            foreach (var part in value.Split(',')) yield return part;
        }
    }

    /// <summary>
    /// The colon of a drive letter (<c>C:\</c>, <c>C:/</c>): not a separator. The drive path itself is a candidate (see
    /// <see cref="DriveAnywhere"/>), so nothing is lost by not splitting there.
    /// </summary>
    private static bool IsDriveColon(string body, int i) =>
        body[i] == ':' && i >= 1 && char.IsAsciiLetter(body[i - 1]) && i + 1 < body.Length && body[i + 1] is '\\' or '/';

    private static bool IsOutside(string word, IReadOnlyList<string> roots)
    {
        if (NullDevices.Contains(word)) return false;
        if (word.StartsWith('~') || word.StartsWith('$') || word.StartsWith('%') || word.StartsWith('\\')) return true;
        var segments = word.Replace('\\', '/').Split('/');
        if (segments.Contains("..")) return true;
        bool drive = DrivePath().IsMatch(word);
        // A drive path means nothing inside a workspace on macOS/Linux: never resolve it against the backend's folder.
        if (drive && !OperatingSystem.IsWindows()) return true;
        bool absolute = word.StartsWith('/') || drive;
        if (!absolute) return false;
        try
        {
            var full = Path.GetFullPath(word);
            return !roots.Any(root => IsInside(full, root));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return true;
        }
    }

    private static bool IsInside(string full, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        var relative = Path.GetRelativePath(Path.GetFullPath(root), full);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }
}
