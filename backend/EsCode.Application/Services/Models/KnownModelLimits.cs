using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Models;

/// <summary>
/// Context window and output limits of well-known hosted models, used when a model's limits were neither
/// entered in Model Studio nor reported by the provider. Values are copied from official documentation only;
/// a model whose limits could not be confirmed there is left out and keeps the conservative default.
///
/// SOURCES (read on 2026-12-14):
///   Gemini : https://aistudio.google.com/docs/models/{model-id} (model card: "Input token limit" /
///            "Output token limit"; for Gemini 4 "Context window (unified input and output token limit)" /
///            "Max output"). https://ai.google.dev/gemini-api/docs/models redirects there.
///   Gemma  : https://ai.google.dev/gemma/docs/core (redirects to https://gemma.ai/models/gemma-4/):
///            "Small models feature a 128K context window, while the medium models support 256K";
///            small = E2B/E4B, medium = 26B A4B and 31B. No output limit is stated, so none is set.
///            The 12B model is not placed in either group there and is left out.
///   Claude : https://platform.claude.com/docs/en/about-claude/models/overview ("Context window" / "Max output").
///   OpenAI : https://developers.openai.com/api/docs/models/{model-id}.md ("context window" / "max output tokens").
///
/// "1M", "200K", "128K"... are written as decimal thousands (1,000,000; 200,000; 128,000) where a page gives
/// only the rounded figure, which is never above the real limit. To update, edit the rows and the date above.
/// </summary>
public static class KnownModelLimits
{
    /// <summary>Window assumed for a model nobody told us about; small enough for any local server.</summary>
    public const int DefaultContextWindow = 32768;

    /// <summary>Output cap assumed for a model nobody told us about.</summary>
    public const int DefaultMaxOutputTokens = 4096;

    public const string RetrievedOn = "2026-12-14";

    private const int GeminiInput = 1_048_576;
    private const int GeminiOutput = 65_536;

    // Exact model ids (after the provider prefix such as "models/" or "google/" is removed) -> limits.
    // An id also matches when it continues with "-latest", a "-YYYYMMDD" date or a "-NNN" version suffix.
    private static readonly (string Id, ModelLimits Limits)[] Table =
    [
        // Gemini 4: unified 1,048,576 window, 65,536 synchronous max output.
        ("gemini-4-carbon", new(GeminiInput, GeminiOutput)),
        ("gemini-4-neon", new(GeminiInput, GeminiOutput)),
        ("gemini-4-hydrogen", new(GeminiInput, GeminiOutput)),
        // Gemini 3.x / 2.5 text models: input limit 1,048,576, output limit 65,536.
        ("gemini-3.8-flash", new(GeminiInput, GeminiOutput)),
        ("gemini-3.6-flash", new(GeminiInput, GeminiOutput)),
        ("gemini-3.5-flash-lite", new(GeminiInput, GeminiOutput)),
        ("gemini-3.1-flash-lite", new(GeminiInput, GeminiOutput)),
        ("gemini-3.1-pro-preview", new(GeminiInput, GeminiOutput)),
        ("gemini-3-flash-preview", new(GeminiInput, GeminiOutput)),
        ("gemini-2.5-flash", new(GeminiInput, GeminiOutput)),
        ("gemini-2.5-flash-lite", new(GeminiInput, GeminiOutput)),
        ("gemini-2.5-pro", new(GeminiInput, GeminiOutput)),
        // Family aliases ("gemini-flash-latest" is the documented example of a "-latest" alias). Every flash,
        // flash-lite and pro text model card above lists the same 1,048,576 / 65,536 limits.
        ("gemini-flash-latest", new(GeminiInput, GeminiOutput)),
        ("gemini-flash-lite-latest", new(GeminiInput, GeminiOutput)),
        ("gemini-pro-latest", new(GeminiInput, GeminiOutput)),

        // Gemma 4 (open weights; usually served locally). Context only.
        // Local builds add tags such as "-it", "-qat" or "-gguf", so any "-..." continuation matches these rows.
        ("gemma-4-e2b", new(128_000, null)),
        ("gemma-4-e4b", new(128_000, null)),
        ("gemma-4-26b-a4b", new(256_000, null)),
        ("gemma-4-31b", new(256_000, null)),

        // Anthropic Claude.
        ("claude-fable-5-2", new(1_000_000, 128_000)),
        ("claude-mythos-5-2", new(1_000_000, 128_000)),
        ("claude-fable-5-1", new(1_000_000, 128_000)),
        ("claude-mythos-5-1", new(1_000_000, 128_000)),
        ("claude-fable-5", new(1_000_000, 128_000)),
        ("claude-mythos-5", new(1_000_000, 128_000)),
        ("claude-opus-5-5", new(1_000_000, 128_000)),
        ("claude-opus-5", new(1_000_000, 128_000)),
        ("claude-opus-4-8", new(1_000_000, 128_000)),
        ("claude-opus-4-7", new(1_000_000, 128_000)),
        ("claude-opus-4-6", new(1_000_000, 128_000)),
        ("claude-opus-4-5", new(200_000, 64_000)),
        ("claude-opus-4-1", new(200_000, 32_000)),
        ("claude-opus-4", new(200_000, 32_000)),
        ("claude-sonnet-5-5", new(1_000_000, 128_000)),
        ("claude-sonnet-5", new(1_000_000, 128_000)),
        ("claude-sonnet-4-6", new(1_000_000, 128_000)),
        ("claude-sonnet-4-5", new(200_000, 64_000)),
        ("claude-sonnet-4", new(200_000, 64_000)),
        ("claude-haiku-5-5", new(1_000_000, 128_000)),
        ("claude-haiku-4-5", new(200_000, 64_000)),

        // OpenAI GPT.
        ("gpt-6.3-astra", new(1_050_000, 128_000)),
        ("gpt-6.2-astra", new(1_050_000, 128_000)),
        ("gpt-6.2-sol", new(1_050_000, 128_000)),
        ("gpt-6.1-sol", new(1_050_000, 128_000)),
        ("gpt-6.1-terra", new(1_050_000, 128_000)),
        ("gpt-6-astra", new(1_050_000, 128_000)),
        ("gpt-6-sol", new(1_050_000, 128_000)),
        ("gpt-6-luna", new(1_050_000, 128_000)),
        ("gpt-5.6-sol", new(1_050_000, 128_000)),
        ("gpt-5.6-terra", new(1_050_000, 128_000)),
        ("gpt-5.6-luna", new(1_050_000, 128_000)),
        ("gpt-5.5", new(1_050_000, 128_000)),
        ("gpt-5.4", new(1_050_000, 128_000)),
        ("gpt-5.4-mini", new(400_000, 128_000)),
        ("gpt-5.2", new(400_000, 128_000))
    ];

    /// <summary>Documented limits of a model id, or null when the id is not in the table.</summary>
    public static ModelLimits? Find(string? modelId)
    {
        var id = StripPrefix((modelId ?? string.Empty).Trim());
        if (id.Length == 0) return null;

        foreach (var (known, limits) in Table)
        {
            if (!id.StartsWith(known, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = id[known.Length..];
            if (IsVersionSuffix(rest) || (IsOpenWeights(known) && rest.StartsWith('-'))) return limits;
        }

        return null;
    }

    /// <summary>
    /// Fills documented limits into a model whose limits the user did not set and that still carries the
    /// generic default (a value a provider or seed reported is kept). Returns true when anything changed.
    /// </summary>
    public static bool ApplyTo(LlmModelInfo model)
    {
        if (model.LimitsUserSet || Find(model.Id) is not { } known) return false;

        var changed = false;
        if (model.ContextWindow is DefaultContextWindow or <= 0 && model.ContextWindow != known.ContextWindow)
        {
            model.ContextWindow = known.ContextWindow;
            changed = true;
        }
        if (known.MaxOutputTokens is { } maxOut && model.MaxOutputTokens is DefaultMaxOutputTokens or <= 0 &&
            model.MaxOutputTokens != maxOut)
        {
            model.MaxOutputTokens = maxOut;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Limits to plan a request with. Precedence: a value the user set in Model Studio, then the documented
    /// limits of a known model (in place of the generic default), then the stored value, then the default.
    /// A model that is not in the provider's list has no output cap unless the table knows one.
    /// </summary>
    public static ModelLimits Effective(LlmProviderConfig provider, string? modelId)
    {
        var model = provider.Models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (model is null)
        {
            // No output cap known: the caller falls back to the user's max-tokens setting.
            return Find(modelId) ?? new ModelLimits(DefaultContextWindow, null);
        }

        var copy = new LlmModelInfo
        {
            Id = model.Id,
            ContextWindow = model.ContextWindow,
            MaxOutputTokens = model.MaxOutputTokens,
            LimitsUserSet = model.LimitsUserSet
        };
        ApplyTo(copy);
        return new ModelLimits(
            copy.ContextWindow > 0 ? copy.ContextWindow : DefaultContextWindow,
            copy.MaxOutputTokens > 0 ? copy.MaxOutputTokens : DefaultMaxOutputTokens);
    }

    /// <summary>Applies <see cref="ApplyTo(LlmModelInfo)"/> to every model of a provider.</summary>
    public static void ApplyTo(LlmProviderConfig provider)
    {
        foreach (var model in provider.Models)
        {
            ApplyTo(model);
        }
    }

    /// <summary>"models/gemini-x" (Gemini list), "google/gemma-4-31b" (LM Studio, OpenRouter) -> the bare id.</summary>
    private static string StripPrefix(string id)
    {
        var slash = id.LastIndexOf('/');
        return slash >= 0 ? id[(slash + 1)..] : id;
    }

    private static bool IsOpenWeights(string knownId) => knownId.StartsWith("gemma-", StringComparison.Ordinal);

    private static bool IsVersionSuffix(string rest)
    {
        if (rest.Length == 0 || rest.Equals("-latest", StringComparison.OrdinalIgnoreCase)) return true;
        if (rest[0] != '-') return false;
        var digits = rest[1..];
        return digits.Length is 3 or 8 && digits.All(char.IsAsciiDigit);
    }
}
