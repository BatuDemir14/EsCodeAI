namespace EsCode.Benchmarks.Definitions;

/// <summary>One benchmark task as loaded from its folder (<c>task.json</c> plus starter, verify and scripted files).</summary>
public sealed record BenchmarkTask
{
    public const string DefaultLanguage = "en";

    public required string Id { get; init; }
    public required string Title { get; init; }

    /// <summary>Toolchain the hidden verification needs: <c>node</c> or <c>python</c>.</summary>
    public required string Toolchain { get; init; }

    /// <summary>Agent mode the prompt is sent in.</summary>
    public string Mode { get; init; } = "agent";

    /// <summary>The task prompt per language code.</summary>
    public required IReadOnlyDictionary<string, string> Prompt { get; init; }

    /// <summary>Optional prompts sent as further turns of the same chat, each per language code.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> FollowUps { get; init; } = [];

    public BenchmarkLimits Limits { get; init; } = new();

    public required VerificationSpec Verify { get; init; }

    /// <summary>Absolute path of the task folder.</summary>
    public string Directory { get; init; } = string.Empty;

    public string StarterDirectory => Path.Combine(Directory, "starter");

    /// <summary>Hidden verification files. They are never inside the agent's workspace while the agent runs.</summary>
    public string VerifyDirectory => Path.Combine(Directory, "verify");

    public string ScriptedDirectory => Path.Combine(Directory, "scripted");

    /// <summary>All prompts of the task in the requested language, falling back to English.</summary>
    public IReadOnlyList<string> PromptsFor(string language)
    {
        var prompts = new List<string> { Pick(Prompt, language) };
        prompts.AddRange(FollowUps.Select(f => Pick(f, language)));
        return prompts;
    }

    private static string Pick(IReadOnlyDictionary<string, string> texts, string language) =>
        texts.TryGetValue(language, out var text) && !string.IsNullOrWhiteSpace(text)
            ? text
            : texts[DefaultLanguage];
}
