using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace EsCode.Benchmarks.Verification;

/// <summary>
/// Finds the toolchains the hidden verifications need by starting <c>&lt;command&gt; --version</c>. A task
/// whose toolchain is missing is reported as skipped instead of failed.
/// </summary>
public sealed partial class ToolchainLocator
{
    private static readonly Dictionary<string, string[]> Candidates = new(StringComparer.Ordinal)
    {
        ["node"] = ["node"],
        ["python"] = ["python3", "python"]
    };

    private readonly ConcurrentDictionary<string, Toolchain?> _cache = new(StringComparer.Ordinal);
    private readonly Func<string, bool>? _isAvailable;

    /// <param name="isAvailable">Test hook: pretends a toolchain is missing when it returns false.</param>
    public ToolchainLocator(Func<string, bool>? isAvailable = null) => _isAvailable = isAvailable;

    [GeneratedRegex(@"\d+\.\d+(\.\d+)?")]
    private static partial Regex VersionNumber();

    public static IReadOnlyCollection<string> KnownNames => Candidates.Keys;

    /// <summary>Executable names a toolchain may be started by (the ones the benchmark approval policy allows).</summary>
    public static IReadOnlyList<string> CommandsOf(string toolchain) =>
        Candidates.TryGetValue(toolchain, out var commands) ? commands : [];

    public Toolchain? Find(string name) => _cache.GetOrAdd(name, Probe);

    private Toolchain? Probe(string name)
    {
        if (!Candidates.TryGetValue(name, out var commands) || _isAvailable?.Invoke(name) == false)
        {
            return null;
        }

        var scratch = Path.GetTempPath();
        foreach (var command in commands)
        {
            ProcessOutcome outcome;
            try
            {
                outcome = ScrubbedProcess
                    .RunAsync(command, ["--version"], scratch, scratch, TimeSpan.FromSeconds(15))
                    .GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                continue;
            }

            var match = VersionNumber().Match(outcome.StdOut + " " + outcome.StdErr);
            if (outcome.Succeeded && match.Success)
            {
                return new Toolchain(name, command, match.Value);
            }
        }

        return null;
    }
}
