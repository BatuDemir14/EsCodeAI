using System.Collections;

namespace EsCode.Benchmarks.Live;

/// <summary>
/// Removes secret-looking variables from the runner's own process environment. The agent's terminal
/// commands inherit the runner's environment, so after the provider key has been read into memory nothing
/// that looks like a key or token is left for code the model wrote to read.
/// </summary>
public static class ProcessEnvironmentScrubber
{
    private static readonly string[] SecretMarkers =
        ["KEY", "TOKEN", "SECRET", "PASSWORD", "PASSWD", "CREDENTIAL", "AUTH", "COOKIE"];

    /// <summary>True when the variable name suggests a secret.</summary>
    public static bool LooksSecret(string name) =>
        SecretMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));

    /// <summary>Removes the named variables and every secret-looking one; returns how many were removed.</summary>
    public static int Scrub(params string?[] alsoRemove)
    {
        var names = Environment.GetEnvironmentVariables().Keys.Cast<object>()
            .Select(k => k.ToString() ?? string.Empty)
            .Where(LooksSecret)
            .Concat(alsoRemove.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        int removed = 0;
        foreach (var name in names)
        {
            if (Environment.GetEnvironmentVariable(name) is not null)
            {
                Environment.SetEnvironmentVariable(name, null);
                removed++;
            }
        }
        return removed;
    }
}
