using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Customization;

/// <summary>
/// Where the IDE loads each kind of project customisation from, relative to a workspace root (always with
/// forward slashes), and the names it accepts. One place for the loaders, the agent tools and the prompt text.
/// </summary>
public static partial class CustomizationPaths
{
    public const string SkillsDirectory = ".escode/skills";
    public const string LegacySkillsDirectory = ".ai/skills";
    public const string SkillFileName = "SKILL.md";
    public const string CommandsDirectory = ".escode/commands";
    public const string RulesDirectory = ".escode/rules";
    public const string HooksFile = ".escode/hooks.json";

    public const int MaxNameLength = 40;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>True for a lower-case name of letters, digits, '-' and '_' (at most 40 characters).</summary>
    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>Lower-cases and trims a name the way the tools accept it (a leading '/' is dropped).</summary>
    public static string NormalizeName(string? name) => (name ?? string.Empty).Trim().TrimStart('/').ToLowerInvariant();

    /// <summary>
    /// A slash command made from a display name: "React Native Test" → "react-native-test" (Turkish letters folded to
    /// ASCII, anything else outside the name rule becomes '-'). Empty when nothing usable is left.
    /// </summary>
    public static string CommandFromDisplayName(string? displayName)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in NormalizeName(displayName?.Replace('İ', 'i')))
        {
            char folded = c switch { 'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u', _ => c };
            bool ok = folded is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-';
            if (ok) sb.Append(folded);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-', '_');
        if (slug.Length > MaxNameLength) slug = slug[..MaxNameLength].TrimEnd('-', '_');
        return IsValidName(slug) ? slug : string.Empty;
    }

    public static string SkillFile(string name) => $"{SkillsDirectory}/{name}/{SkillFileName}";

    public static string CommandFile(string name) => $"{CommandsDirectory}/{name}.md";

    public static string RuleFile(string name) => $"{RulesDirectory}/{name}.md";

    public const string NameRuleText = "lower-case letters, digits, '-' and '_' only, at most 40 characters (e.g. \"pdf-summary\")";
}
