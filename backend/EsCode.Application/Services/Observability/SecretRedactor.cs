using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Removes secrets from text that leaves the app (session exports). Applied in this order: private key blocks,
/// secret values the app knows (API keys, MCP and hook secrets), the per-launch API token, provider key formats
/// (<c>sk-ant-…</c>, <c>sk-…</c>, <c>AIza…</c>, <c>gsk_…</c>, <c>xai-…</c>, GitHub, AWS, Slack, Hugging Face, Tavily,
/// JWTs), bearer and basic credentials, user:password in URLs, passwords in connection strings, values of
/// secret-named keys (<c>API_KEY=</c>, <c>"token": "…"</c>), dotenv-style blocks, and finally the home
/// directory, which becomes <c>~</c>.
/// </summary>
public sealed partial class SecretRedactor
{
    public const string Marker = "[REDACTED]";
    public const int MinLiteralLength = 6;

    private readonly List<string> _literals;
    private readonly Func<string, bool>? _isSecret;
    private readonly List<string> _homeForms = [];

    /// <param name="literals">Secret values to remove wherever they appear.</param>
    /// <param name="isSecret">Recognises a secret that cannot be listed (the API token, known only by its hash).</param>
    /// <param name="homeDirectory">Replaced by <c>~</c>; null leaves paths alone.</param>
    /// <summary>Pattern rules only (no known values, paths kept): used while a turn runs, before anything is stored.</summary>
    public static SecretRedactor PatternsOnly { get; } = new([], null, null);

    public const string EnvFileOmitted = "[.env dosyası içeriği dışa aktarılmadı]";

    public SecretRedactor(IEnumerable<string> literals, Func<string, bool>? isSecret, string? homeDirectory)
    {
        _literals = literals
            .Select(l => l?.Trim() ?? string.Empty)
            .Where(l => l.Length >= MinLiteralLength)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(l => l.Length)
            .ToList();
        _isSecret = isSecret;
        if (!string.IsNullOrWhiteSpace(homeDirectory) && homeDirectory.Trim().Length > 3)
        {
            var home = homeDirectory.Trim().TrimEnd('/', '\\');
            _homeForms.Add(home);
            if (home.Contains('\\'))
            {
                _homeForms.Add(home.Replace('\\', '/'));
                _homeForms.Add(home.Replace("\\", "\\\\"));
            }
            _homeForms.Sort((a, b) => b.Length.CompareTo(a.Length));
        }
    }

    /// <summary>True for a path whose file is a dotenv file (<c>.env</c>, <c>.env.local</c>, <c>prod.env</c>…).</summary>
    public static bool IsEnvFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var name = path.Replace('\\', '/').TrimEnd('/');
        name = name[(name.LastIndexOf('/') + 1)..];
        if (name.Contains(':')) name = name[(name.LastIndexOf(':') + 1)..];
        return name.Equals(".env", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".env", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the text names a dotenv file (a path such as <c>.env</c>, <c>app/.env.local</c>, <c>prod.env</c>, or grep output <c>.env:3:</c>).</summary>
    public static bool ReferencesEnvFile(string? text) =>
        !string.IsNullOrEmpty(text) && text.Contains("env", StringComparison.OrdinalIgnoreCase) && EnvFileReference().IsMatch(text);

    /// <summary>
    /// True when tool arguments name a dotenv file: every string value of the JSON is checked as a path and as text
    /// (a command such as <c>cat .env.local</c>). Arguments that are not valid JSON count as touching one (fail closed).
    /// </summary>
    public static bool ArgumentsTouchEnvFile(string? argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson)) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argumentsJson);
            return AnyEnvString(doc.RootElement);
        }
        catch (System.Text.Json.JsonException)
        {
            return true;
        }
    }

    private static bool AnyEnvString(System.Text.Json.JsonElement element) => element.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => element.GetString() is { } value && (IsEnvFilePath(value) || ReferencesEnvFile(value)),
        System.Text.Json.JsonValueKind.Object => element.EnumerateObject().Any(p => AnyEnvString(p.Value)),
        System.Text.Json.JsonValueKind.Array => element.EnumerateArray().Any(AnyEnvString),
        _ => false
    };

    /// <summary>
    /// A tool result to keep: redacted, then capped; replaced as a whole by <see cref="EnvFileOmitted"/> when it
    /// names a dotenv file, since its lines are then most likely the file's values.
    /// </summary>
    public string RedactToolText(string? text, int maxChars) =>
        ReferencesEnvFile(text) ? EnvFileOmitted : TraceText.Cap(Redact(text), maxChars);

    /// <summary>
    /// As <see cref="RedactToolText"/> for a short preview: only a window of the text (four times the preview, ending
    /// outside any word-like run) is redacted, so recording a large tool result stays cheap.
    /// </summary>
    public string RedactPreview(string? text, int maxChars) =>
        ReferencesEnvFile(text) ? EnvFileOmitted : TraceText.Cap(Redact(TraceText.Window(text, maxChars * 4)), maxChars);

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        text = PrivateKeyBlock().Replace(text, Marker);
        foreach (var literal in _literals)
        {
            text = text.Replace(literal, Marker, StringComparison.Ordinal);
        }
        if (_isSecret is not null)
        {
            text = TokenCandidate().Replace(text, m => _isSecret(m.Value) ? Marker : m.Value);
        }
        text = ProviderKey().Replace(text, Marker);
        text = AuthorizationCredential().Replace(text, m => m.Groups["scheme"].Value + " " + Marker);
        text = UrlCredentials().Replace(text, m => m.Groups["head"].Value + Marker + "@");
        text = ConnectionStringPassword().Replace(text, m => m.Groups["key"].Value + m.Groups["sep"].Value + Marker);
        text = ConnectionStringsSetting().Replace(text, m => m.Groups["head"].Value + Marker);
        text = SecretNamedValue().Replace(text, RedactNamedValue);
        text = HighEntropyNearSecretName().Replace(text, m =>
            ShannonEntropy(m.Groups["value"].Value) >= MinTokenEntropyBits ? m.Groups["head"].Value + Marker : m.Value);
        text = RedactDotEnvBlock(text);
        foreach (var home in _homeForms)
        {
            text = text.Replace(home, "~", StringComparison.OrdinalIgnoreCase);
        }
        return text;
    }

    /// <summary>Bits per character above which a long run next to a secret-ish word is treated as a credential.</summary>
    public const double MinTokenEntropyBits = 3.0;

    public static double ShannonEntropy(string value)
    {
        if (value.Length == 0) return 0;
        var counts = new Dictionary<char, int>();
        foreach (var c in value) counts[c] = counts.GetValueOrDefault(c) + 1;
        double entropy = 0;
        foreach (var n in counts.Values)
        {
            double p = (double)n / value.Length;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    private static string RedactNamedValue(Match m)
    {
        var value = m.Groups["value"].Value.Trim('"', '\'');
        if (value.Length == 0 || value == Marker || bool.TryParse(value, out _) || double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) ||
            value.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            return m.Value;
        }
        return m.Groups["key"].Value + m.Groups["sep"].Value + Marker;
    }

    /// <summary>Two or more <c>NAME=value</c> lines look like a dotenv file: every value goes.</summary>
    private static string RedactDotEnvBlock(string text)
    {
        var matches = DotEnvLine().Matches(text);
        if (matches.Count < 2) return text;
        return DotEnvLine().Replace(text, m => m.Groups["head"].Value + Marker);
    }

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|$)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PrivateKeyBlock();

    [GeneratedRegex(@"(?<![A-Za-z0-9_\-])[A-Za-z0-9_\-]{32,128}(?![A-Za-z0-9_\-])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex TokenCandidate();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9])(?:sk-ant-[A-Za-z0-9_\-]{8,}|sk-(?:proj-|svcacct-|or-v1-)?[A-Za-z0-9_\-]{16,}|AIza[0-9A-Za-z_\-]{20,}|gsk_[A-Za-z0-9]{16,}|xai-[A-Za-z0-9]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_\-]{16,}|(?:AKIA|ASIA)[0-9A-Z]{16}|(?:sk|rk|pk)_(?:live|test)_[A-Za-z0-9]{10,}|xox[abeoprs]-[A-Za-z0-9\-]{10,}|hf_[A-Za-z0-9]{20,}|tvly-[A-Za-z0-9_\-]{16,}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,})",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ProviderKey();

    [GeneratedRegex(@"(?<scheme>\b(?:Bearer|Basic|Token))\s+(?!\[REDACTED\])[A-Za-z0-9._~+/=\-]{8,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex AuthorizationCredential();

    [GeneratedRegex(@"(?<head>\b[a-zA-Z][a-zA-Z0-9+.\-]*://[^\s:/@""'<>]+:)(?!\[REDACTED\])[^\s@/""'<>]+@", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"(?<key>\b(?:password|pwd|passwd))(?<sep>\s*=\s*)(?!\[REDACTED\])(?:""[^""]*""|'[^']*'|[^;""'\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ConnectionStringPassword();

    [GeneratedRegex(
        @"(?<key>[""']?\b[A-Za-z0-9_.\-]*(?:api[_\-]?key|apikey|_key|secret|token|password|passwd|pwd|access[_\-]?key|private[_\-]?key|auth[_\-]?key|credentials?)\b[""']?)(?<sep>\s*[:=]\s*)(?<value>""[^""\r\n]*""|'[^'\r\n]*'|[^\s""',;{}\]]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex SecretNamedValue();

    [GeneratedRegex(@"(?<head>(?:key|token|secret|passw(?:or)?d|credential|auth\w*|bearer)[^\r\n]{0,40}?)(?<![A-Za-z0-9+/=_\-])(?<value>[A-Za-z0-9+/=_\-]{32,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex HighEntropyNearSecretName();

    [GeneratedRegex(@"(?<head>\bConnectionStrings(?:__|:)[A-Za-z0-9_]+[""']?\s*[:=]\s*)(?!\[REDACTED\])[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ConnectionStringsSetting();

    [GeneratedRegex(@"(?:^|[\s""'`(=:,\[])(?:[A-Za-z]:)?(?:[\w.\-~]*[/\\])*(?:\.env(?:\.[\w\-]+)*|[\w\-.]+\.env)(?=$|[\s""'`:),;\]/\\])", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex EnvFileReference();

    [GeneratedRegex(@"(?<head>^[ \t]*(?:export[ \t]+)?[A-Z][A-Z0-9_]{1,63}[ \t]*=[ \t]*)(?!\[REDACTED\])(?=\S)[^\r\n]+", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex DotEnvLine();
}
