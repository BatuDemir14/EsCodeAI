namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// The environment a language server gets: the app's own, minus EsCode's tokens and anything that looks like a
/// credential (provider API keys, tokens, secrets, passwords). Unlike the benchmark sandbox the user's HOME and
/// PATH stay, because servers need the user's SDKs, global npm packages and NuGet cache.
/// </summary>
public static class LanguageServerEnvironment
{
    private static readonly string[] SensitiveFragments =
    [
        "API_KEY", "APIKEY", "TOKEN", "SECRET", "PASSWORD", "PASSWD", "CREDENTIAL", "PRIVATE_KEY", "ACCESS_KEY"
    ];

    private static readonly string[] SensitivePrefixes = ["ESCODE_", "OPENAI", "ANTHROPIC", "GEMINI", "MISTRAL", "GROQ", "OPENROUTER"];

    public static void Scrub(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys.ToList())
        {
            if (IsSensitive(name)) environment.Remove(name);
        }
        environment["NO_COLOR"] = "1";
        environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        environment["DOTNET_NOLOGO"] = "1";
    }

    public static bool IsSensitive(string name)
    {
        var upper = name.ToUpperInvariant();
        return SensitivePrefixes.Any(p => upper.StartsWith(p, StringComparison.Ordinal)) ||
               SensitiveFragments.Any(f => upper.Contains(f, StringComparison.Ordinal));
    }
}
