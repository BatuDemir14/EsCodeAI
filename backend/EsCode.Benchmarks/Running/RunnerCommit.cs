using EsCode.Benchmarks.Verification;

namespace EsCode.Benchmarks.Running;

/// <summary>The short commit of the source tree the runner was built from, for the report header.</summary>
public static class RunnerCommit
{
    public const string Unknown = "unknown";

    public static string Resolve()
    {
        try
        {
            var scratch = Path.GetTempPath();
            var git = ScrubbedProcess
                .RunAsync("git", ["rev-parse", "--short=10", "HEAD"], AppContext.BaseDirectory, scratch, TimeSpan.FromSeconds(10))
                .GetAwaiter().GetResult();
            var commit = git.StdOut.Trim();
            if (git.Succeeded && commit.Length is >= 7 and <= 40 && commit.All(Uri.IsHexDigit))
            {
                return commit;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            // Fall through to the CI variable.
        }

        var sha = Environment.GetEnvironmentVariable("GITHUB_SHA");
        return !string.IsNullOrWhiteSpace(sha) && sha.Length >= 10 && sha.All(Uri.IsHexDigit) ? sha[..10] : Unknown;
    }
}
