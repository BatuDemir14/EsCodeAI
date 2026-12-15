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

    private static readonly HashSet<string> NullDevices = new(StringComparer.OrdinalIgnoreCase) { "/dev/null", "nul", "$null" };

    /// <summary>The reason to ask, or null when the rules have nothing against the command.</summary>
    public static string? AskReason(
        CommandAssessment assessment,
        string command,
        IReadOnlyList<string> workspaceRoots,
        IReadOnlyList<string> writtenFiles)
    {
        if (assessment.Hits.Count > 0)
        {
            return $"Koruma kuralları bu komut hakkında bulgu bildirdi ({assessment.RuleCodes}); her kipte sorulur.";
        }

        var words = Separators().Split(command ?? string.Empty)
            .Select(w => w.Trim('\'', '"'))
            .Where(w => w.Length > 0)
            .SelectMany(w => w.Contains('=') ? [w, w[(w.IndexOf('=') + 1)..]] : new[] { w })
            .ToList();

        if (SecretRedactor.ReferencesEnvFile(command) || words.Any(w => SecretPath().IsMatch(w)))
        {
            return "Komut gizli bilgi içerebilecek bir dosyaya (.env, anahtar, kimlik bilgisi) dokunuyor.";
        }

        if (words.FirstOrDefault(w => IsOutside(w, workspaceRoots)) is { } outside)
        {
            return $"Komut çalışma alanı dışındaki bir yola başvuruyor ({outside}).";
        }

        return AgentWrittenCode.AskReason(command ?? string.Empty, writtenFiles);
    }

    private static bool IsOutside(string word, IReadOnlyList<string> roots)
    {
        if (NullDevices.Contains(word)) return false;
        if (word.StartsWith('~') || word.StartsWith('$') || word.StartsWith('%') || word.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        var segments = word.Replace('\\', '/').Split('/');
        if (segments.Contains("..")) return true;
        bool absolute = word.StartsWith('/') || DrivePath().IsMatch(word);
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
