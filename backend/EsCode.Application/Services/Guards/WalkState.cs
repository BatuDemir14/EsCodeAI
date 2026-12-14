namespace EsCode.Application.Services.Guards;

/// <summary>What <see cref="DestructiveCommandClassifier"/> carries while it walks a command line and the scripts nested in it.</summary>
/// <param name="FromStdin">True under <c>xargs</c>: the command's operands arrive on stdin and cannot be known.</param>
/// <param name="Segment">The simple command being judged, for where its stdin comes from; null in nested scripts.</param>
internal sealed record WalkState(PathProbe Paths, DestructiveFindings Findings, ShellDialect Dialect, int Depth, bool FromStdin = false, ShellSegment? Segment = null)
{
    /// <summary>The state for a script nested one level deeper (a substitution, <c>sh -c</c>, <c>eval</c> …), optionally in another dialect.</summary>
    public WalkState Nested(ShellDialect? dialect = null) => this with { Dialect = dialect ?? Dialect, Depth = Depth + 1, FromStdin = false, Segment = null };

    public bool Exists(ShellWord word) => word.Readings.Any(Paths.Exists);

    public bool IsDirectory(ShellWord word) => word.Readings.Any(Paths.IsDirectory);

    public void Unsure(string reason, string raw) =>
        Findings.Add(DestructiveFindings.Unsure, $"{reason}: {DestructiveCommandClassifier.Shorten(raw)}");
}
