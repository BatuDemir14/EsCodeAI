using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// The form of a workspace-relative path the protection rules match on (issue #52), so a protected file cannot be
/// reached under a disguised name: slashes unified, <c>.</c> and <c>..</c> segments resolved, each segment
/// Unicode-normalised (NFKD with marks dropped, fullwidth folded to ASCII), common Cyrillic/Greek look-alike letters folded to Latin, trailing dots and spaces trimmed
/// for matching and lower-cased. A path that could reach a file under another spelling is <see cref="Result.Unsure"/>
/// (protected): an 8.3 short name (<c>GITHUB~1</c>), a <c>:</c> (alternate data stream, drive), a Windows device name
/// (<c>CON</c>, <c>NUL</c>, <c>COM1</c> … with or without extension), a <c>\\?\</c>/<c>\\.\</c>/UNC prefix, a trailing dot or
/// space, a climb above the root, or a segment that cannot be normalised.
/// Symlinks are resolved by the caller before the path gets here.
/// </summary>
public static class GuardPath
{
    public readonly record struct Result(string Path, bool Unsure)
    {
        public string FileName => Path.Split('/')[^1];
    }

    private static readonly Regex ShortName = new(@"~\d", RegexOptions.CultureInvariant);
    private static readonly Regex DeviceName = new(@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]|conin\$|conout\$)(\..*)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Dictionary<char, char> LookAlikes = new()
    {
        ['а'] = 'a',
        ['е'] = 'e',
        ['о'] = 'o',
        ['р'] = 'p',
        ['с'] = 'c',
        ['у'] = 'y',
        ['х'] = 'x',
        ['і'] = 'i',
        ['ј'] = 'j',
        ['ѕ'] = 's',
        ['ԁ'] = 'd',
        ['ԛ'] = 'q',
        ['ԝ'] = 'w',
        ['һ'] = 'h',
        ['ӏ'] = 'l',
        ['к'] = 'k',
        ['м'] = 'm',
        ['т'] = 't',
        ['в'] = 'b',
        ['н'] = 'h',
        ['А'] = 'a',
        ['Е'] = 'e',
        ['О'] = 'o',
        ['Р'] = 'p',
        ['С'] = 'c',
        ['Т'] = 't',
        ['Х'] = 'x',
        ['ο'] = 'o',
        ['α'] = 'a',
        ['ε'] = 'e',
        ['ι'] = 'i',
        ['κ'] = 'k',
        ['ν'] = 'v',
        ['ρ'] = 'p',
        ['τ'] = 't',
        ['υ'] = 'u',
        ['χ'] = 'x',
        ['Ο'] = 'o',
        ['Α'] = 'a',
        ['Ε'] = 'e',
        ['Ι'] = 'i',
        ['Κ'] = 'k',
        ['Ν'] = 'n',
        ['Ρ'] = 'p',
        ['Τ'] = 't',
        ['ı'] = 'i',
        ['İ'] = 'i',
        ['‐'] = '-',
        ['‑'] = '-',
        ['–'] = '-',
        ['—'] = '-',
        ['․'] = '.',
        ['。'] = '.'
    };

    public static Result Normalize(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return new Result(string.Empty, true);
        // \\?\ and \\.\ (device / long-path) prefixes, UNC paths.
        if (relativePath.StartsWith(@"\\", StringComparison.Ordinal) || relativePath.StartsWith("//", StringComparison.Ordinal)) return new Result(relativePath, true);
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
            // 8.3 short names, alternate data streams / drive letters, device names and trailing dots/spaces (which
            // Windows strips) can all reach a protected file under another spelling.
            if (ShortName.IsMatch(folded) || folded.Contains(':') || DeviceName.IsMatch(folded) || raw.EndsWith('.') && raw is not ("." or "..") || raw.EndsWith(' '))
            {
                unsure = true;
            }
            segments.Add(folded);
        }
        return new Result(string.Join('/', segments), unsure || segments.Count == 0);
    }

    private static string Fold(string segment)
    {
        // NFKD splits compatibility forms (fullwidth, ligatures, modifier letters) and accents apart; then marks and
        // format characters are dropped and look-alike letters folded, so ".ｅｎｖ", ".e\u0301nv" or ".еnv" match ".env".
        var decomposed = segment.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            var mapped = LookAlikes.TryGetValue(c, out var latin) ? latin : c;
            sb.Append(mapped is >= '\uFF01' and <= '\uFF5E' ? (char)(mapped - 0xFEE0) : mapped);
        }
        var trimmed = sb.ToString().TrimEnd('.', ' ');
        // "." and ".." stay as they are (TrimEnd would empty them).
        return segment is "." or ".." ? segment : trimmed.ToLowerInvariant();
    }
}
