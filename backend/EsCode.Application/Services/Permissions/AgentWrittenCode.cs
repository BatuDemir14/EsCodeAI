using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// Recognises commands that would execute code the agent wrote in the current turn (issue #55): running tests after
/// the agent created or changed a test file (a test entry point executes those tests), or naming a file the agent
/// wrote as an operand (<c>node tools/gen.js</c>), or any command at all (except provably read-only ones, which never
/// reach these rules) after the agent changed a configuration, setup or build-script file this turn
/// (<see cref="BuildConfigFiles"/>). In Auto mode such commands are asked about first. Remaining tradeoff: an entry point after ordinary source edits still runs unasked, and
/// tests execute that agent-edited source; that is the point of Auto mode (issue #55).
/// </summary>
public static partial class AgentWrittenCode
{
    [GeneratedRegex(
        @"^\s*(npm\s+(run\s+)?test|yarn\s+(run\s+)?test|pnpm\s+(run\s+)?test|npx\s+(vitest|jest|mocha)|vitest|jest|mocha|" +
        @"dotnet\s+test|pytest|python3?\s+-m\s+(pytest|unittest)|node\s+--test|cargo\s+test|go\s+test|deno\s+test|bun\s+test)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TestCommand();

    [GeneratedRegex(@"[\s;&|<>()`]+")]
    private static partial Regex Separators();

    /// <summary>CartTests, CartTest, CartSpec (C#, Java, Kotlin naming).</summary>
    [GeneratedRegex(@"[a-z0-9](Tests?|Spec)$")]
    private static partial Regex CamelCaseTestName();

    private static readonly HashSet<string> TestFolders = new(StringComparer.OrdinalIgnoreCase) { "test", "tests", "__tests__", "spec", "specs" };

    public static bool IsTestCommand(string command) => TestCommand().IsMatch(command ?? string.Empty);

    /// <summary>True for a test source file by its name or folder (foo.test.ts, foo_test.go, test_foo.py, FooTests.cs, tests/…).</summary>
    public static bool IsTestFile(string relativePath)
    {
        var normalized = (relativePath ?? string.Empty).Replace('\\', '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return false;
        if (segments[..^1].Any(TestFolders.Contains)) return true;
        var name = segments[^1].ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(name);
        return name.Contains(".test.", StringComparison.Ordinal) || name.Contains(".spec.", StringComparison.Ordinal) ||
               stem.EndsWith("_test", StringComparison.Ordinal) || stem.EndsWith("_spec", StringComparison.Ordinal) ||
               stem.StartsWith("test_", StringComparison.Ordinal) || stem is "test" or "tests" ||
               CamelCaseTestName().IsMatch(Path.GetFileNameWithoutExtension(segments[^1]));
    }

    /// <summary>The reason to ask, or null when the command runs nothing the agent wrote this turn.</summary>
    /// <param name="writtenFiles">Workspace-relative paths of this turn's diffs.</param>
    /// <param name="writtenCanonicalPaths">Canonical full paths the write tools resolved this turn (symlinks resolved).</param>
    public static string? AskReason(string command, IReadOnlyList<string> writtenFiles, IReadOnlyList<string>? writtenCanonicalPaths = null)
    {
        if (writtenFiles.Count == 0 && writtenCanonicalPaths is not { Count: > 0 }) return null;
        // Fail closed: once the agent wrote or kept a build/test configuration or setup file this turn, every
        // command that is not provably read-only asks until the turn ends; any command could execute it.
        if ((writtenCanonicalPaths ?? []).Concat(writtenFiles).FirstOrDefault(BuildConfigFiles.IsConfigFile) is { } config)
        {
            return $"Ajan bu turda derleme/test yapılandırmasını ya da kurulum dosyasını değiştirdi ({config}); " +
                   "tur bitene kadar salt okunur olmayan her komut önce sorulur.";
        }
        if (IsTestCommand(command) && writtenFiles.Any(IsTestFile))
        {
            return "Ajanın bu turda yazdığı ya da değiştirdiği testler çalıştırılacak (test komutları ajanın yazdığı kodu yürütür).";
        }

        var written = writtenFiles.Select(Normalize).Where(w => w.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = written.Select(w => w[(w.LastIndexOf('/') + 1)..]).Where(n => n.Contains('.')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var token in Separators().Split(command ?? string.Empty))
        {
            var word = Normalize(token.Trim('\'', '"'));
            if (word.Length == 0) continue;
            if (written.Contains(word) || names.Contains(word) || written.Any(w => word.EndsWith("/" + w, StringComparison.OrdinalIgnoreCase)))
            {
                return $"Ajanın bu turda yazdığı bir dosya ({word}) komutta kullanılıyor; ajanın yazdığı kod onaysız çalıştırılmaz.";
            }
        }
        return null;
    }

    /// <summary>A written-file path or command word as one comparable form: <c>/</c> separators, no <c>./</c>, no <c>root:</c> prefix.</summary>
    public static string Normalize(string path)
    {
        var p = path.Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        var colon = p.IndexOf(':');
        // rootName:relative addresses of multi-root workspaces (but not a Windows drive letter).
        if (colon > 1) p = p[(colon + 1)..];
        return p.Trim('/');
    }
}
