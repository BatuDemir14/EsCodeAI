using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// The <c>matcher</c> of a hook: a regular expression over the tool name that has to match the whole name
/// (it is anchored, so <c>write_file</c> does not match <c>batch_write_files</c>), case-insensitive. Empty or
/// <c>*</c> matches every tool. Patterns run with a time limit; a pattern that times out matches nothing.
/// </summary>
public static class HookMatcher
{
    public const int MaxLength = 200;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly ConcurrentDictionary<string, Regex> Cache = new(StringComparer.Ordinal);

    public static bool MatchesAll(string? matcher) => string.IsNullOrWhiteSpace(matcher) || matcher.Trim() == "*";

    /// <summary>Null when the pattern is usable; otherwise the Turkish reason.</summary>
    public static string? Validate(string? matcher)
    {
        if (MatchesAll(matcher)) return null;
        if (matcher!.Length > MaxLength) return $"matcher en fazla {MaxLength} karakter olabilir.";
        try
        {
            _ = Compile(matcher);
            return null;
        }
        catch (ArgumentException)
        {
            return "matcher geçerli bir düzenli ifade değil.";
        }
    }

    public static bool Matches(string? matcher, string? toolName)
    {
        if (MatchesAll(matcher)) return true;
        if (string.IsNullOrEmpty(toolName)) return false;
        try
        {
            return Compile(matcher!).IsMatch(toolName);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static Regex Compile(string matcher) => Cache.GetOrAdd(matcher, m => new Regex(
        $"^(?:{m.Trim()})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        MatchTimeout));
}
