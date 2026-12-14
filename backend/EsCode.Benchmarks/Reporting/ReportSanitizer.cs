namespace EsCode.Benchmarks.Reporting;

/// <summary>
/// Everything the runner writes (reports, notes, console lines) passes through here: secret values are
/// replaced by <c>[REDACTED]</c> and machine paths (the run's temp directories, the home directory) by
/// placeholders.
/// </summary>
public sealed class ReportSanitizer
{
    public const string RedactedMarker = "[REDACTED]";

    private const int MinSecretLength = 4;

    private readonly object _gate = new();
    private readonly List<string> _secrets = new();
    private readonly List<(string Path, string Label)> _paths = new();

    public ReportSanitizer()
    {
        AddPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "<home>");
    }

    public void AddSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Trim().Length < MinSecretLength)
        {
            return;
        }

        lock (_gate)
        {
            _secrets.Add(secret.Trim());
            _secrets.Sort((a, b) => b.Length.CompareTo(a.Length));
        }
    }

    public void AddPath(string? path, string label)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Trim().Length < 4)
        {
            return;
        }

        var trimmed = path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        lock (_gate)
        {
            _paths.Add((trimmed, label));
            if (trimmed.Contains('\\'))
            {
                _paths.Add((trimmed.Replace('\\', '/'), label));
            }
            // macOS reports the same temp directory with and without the /private prefix.
            if (trimmed.StartsWith("/private/", StringComparison.Ordinal))
            {
                _paths.Add((trimmed["/private".Length..], label));
            }
            else if (trimmed.StartsWith("/var/", StringComparison.Ordinal) || trimmed.StartsWith("/tmp/", StringComparison.Ordinal))
            {
                _paths.Add(("/private" + trimmed, label));
            }
            _paths.Sort((a, b) => b.Path.Length.CompareTo(a.Path.Length));
        }
    }

    public string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        lock (_gate)
        {
            foreach (var secret in _secrets)
            {
                text = text.Replace(secret, RedactedMarker, StringComparison.Ordinal);
            }
            foreach (var (path, label) in _paths)
            {
                text = text.Replace(path, label, StringComparison.OrdinalIgnoreCase);
            }
        }

        return text;
    }
}
