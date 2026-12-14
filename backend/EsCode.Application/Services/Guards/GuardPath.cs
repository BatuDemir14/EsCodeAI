using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The form of a workspace-relative path the protection rules match on (issue #52), so a protected file cannot be
/// reached under a disguised name: slashes unified, <c>.</c> and <c>..</c> segments resolved, each segment
/// Unicode-normalised (NFKC), common Cyrillic/Greek look-alike letters folded to Latin, trailing dots and spaces trimmed
/// (Windows ignores them) and lower-cased. A segment that looks like an 8.3 short name (<c>GITHUB~1</c>), a path that
/// climbs above the root, or one that cannot be read is <see cref="Result.Unsure"/>: protected.
/// Symlinks are resolved by the caller before the path gets here.
/// </summary>
public static class GuardPath
{
    public readonly record struct Result(string Path, bool Unsure)
    {
        public string FileName => Path.Split('/')[^1];
    }

    private static readonly Regex ShortName = new(@"~\d", RegexOptions.CultureInvariant);

    private static readonly Dictionary<char, char> LookAlikes = new()
    {
        ['а'] = 'a', ['е'] = 'e', ['о'] = 'o', ['р'] = 'p', ['с'] = 'c', ['у'] = 'y', ['х'] = 'x', ['і'] = 'i', ['ј'] = 'j',
        ['ѕ'] = 's', ['ԁ'] = 'd', ['ԛ'] = 'q', ['ԝ'] = 'w', ['һ'] = 'h', ['ӏ'] = 'l', ['к'] = 'k', ['м'] = 'm', ['т'] = 't',
        ['в'] = 'b', ['н'] = 'h', ['А'] = 'a', ['Е'] = 'e', ['О'] = 'o', ['Р'] = 'p', ['С'] = 'c', ['Т'] = 't', ['Х'] = 'x',
        ['ο'] = 'o', ['α'] = 'a', ['ε'] = 'e', ['ι'] = 'i', ['κ'] = 'k', ['ν'] = 'v', ['ρ'] = 'p', ['τ'] = 't', ['υ'] = 'u',
        ['χ'] = 'x', ['Ο'] = 'o', ['Α'] = 'a', ['Ε'] = 'e', ['Ι'] = 'i', ['Κ'] = 'k', ['Ν'] = 'n', ['Ρ'] = 'p', ['Τ'] = 't',
        ['ı'] = 'i', ['İ'] = 'i', ['‐'] = '-', ['‑'] = '-', ['–'] = '-', ['—'] = '-', ['․'] = '.', ['。'] = '.'
    };

    public static Result Normalize(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return new Result(string.Empty, true);
        var segments = new List<string>();
        bool unsure = false;
        foreach (var raw in relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            string folded;
            try
            {
                folded = Fold(raw);
            }
            catch (ArgumentException)
            {
                return new Result(relativePath, true);
            }
            if (folded is "" or ".") continue;
            if (folded == "..")
            {
                if (segments.Count == 0) unsure = true;
                else segments.RemoveAt(segments.Count - 1);
                continue;
            }
            if (ShortName.IsMatch(folded)) unsure = true;
            segments.Add(folded);
        }
        return new Result(string.Join('/', segments), unsure || segments.Count == 0);
    }

    private static string Fold(string segment)
    {
        var normalized = segment.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark) continue; // zero-width, combining marks
            sb.Append(LookAlikes.TryGetValue(c, out var latin) ? latin : c);
        }
        var trimmed = sb.ToString().TrimEnd('.', ' ');
        // "." and ".." stay as they are (TrimEnd would empty them).
        return segment is "." or ".." ? segment : trimmed.ToLowerInvariant();
    }
}
