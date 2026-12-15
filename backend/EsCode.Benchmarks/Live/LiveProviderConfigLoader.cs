using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Running;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Benchmarks.Live;

/// <summary>
/// Builds the model target of a live run. The key is read from the environment at run time and is kept in
/// memory only; error messages never repeat a value the user supplied where a key could have been pasted.
/// </summary>
public static partial class LiveProviderConfigLoader
{
    public const string ProviderVariable = "ESCODE_BENCH_PROVIDER";
    public const string BaseUrlVariable = "ESCODE_BENCH_BASE_URL";
    public const string ModelVariable = "ESCODE_BENCH_MODEL";
    public const string ApiKeyEnvVariable = "ESCODE_BENCH_API_KEY_ENV";
    public const string InputPriceVariable = "ESCODE_BENCH_INPUT_PRICE_PER_MTOK";
    public const string OutputPriceVariable = "ESCODE_BENCH_OUTPUT_PRICE_PER_MTOK";
    public const string ContextWindowVariable = "ESCODE_BENCH_CONTEXT_WINDOW";
    public const string MaxOutputTokensVariable = "ESCODE_BENCH_MAX_OUTPUT_TOKENS";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex EnvironmentVariableName();

    public static LiveProviderConfig FromFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new BenchmarkUsageException("The provider config file was not found.");
        }

        try
        {
            return JsonSerializer.Deserialize<LiveProviderConfig>(File.ReadAllText(path), Json)
                ?? throw new BenchmarkUsageException("The provider config file is empty.");
        }
        catch (JsonException)
        {
            // The parser's message could quote the offending text, which might be a pasted key.
            throw new BenchmarkUsageException(
                "The provider config file is not valid. Allowed properties: providerType, baseUrl, modelId, apiKeyEnv, " +
                "inputPricePerMTok, outputPricePerMTok, cachedInputPricePerMTok, cacheWriteInputPricePerMTok, contextWindow, " +
                "maxOutputTokens. The API key itself must not be in the file: put the NAME of the environment variable " +
                "that holds it in apiKeyEnv.");
        }
    }

    public static LiveProviderConfig FromEnvironment(Func<string, string?> getVariable) => new()
    {
        ProviderType = getVariable(ProviderVariable) ?? string.Empty,
        BaseUrl = getVariable(BaseUrlVariable) ?? string.Empty,
        ModelId = getVariable(ModelVariable) ?? string.Empty,
        ApiKeyEnv = getVariable(ApiKeyEnvVariable),
        InputPricePerMTok = ParseDecimal(getVariable(InputPriceVariable), InputPriceVariable),
        OutputPricePerMTok = ParseDecimal(getVariable(OutputPriceVariable), OutputPriceVariable),
        ContextWindow = ParseInt(getVariable(ContextWindowVariable), ContextWindowVariable),
        MaxOutputTokens = ParseInt(getVariable(MaxOutputTokensVariable), MaxOutputTokensVariable)
    };

    /// <summary>Validates the configuration and reads the key from the environment.</summary>
    public static ModelTarget CreateTarget(LiveProviderConfig config, Func<string, string?> getVariable)
    {
        var (kind, label) = (config.ProviderType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "openai" or "openai-compatible" or "openai_compatible" => (LlmProviderKind.OpenAiCompatible, "openai-compatible"),
            "anthropic" => (LlmProviderKind.Anthropic, "anthropic"),
            "lcw" or "lcw-gpt" or "lcwgpt" => (LlmProviderKind.LcwGpt, "lcw-gpt"),
            "" => throw new BenchmarkUsageException(
                $"Live mode needs a provider: set {ProviderVariable}, {BaseUrlVariable} and {ModelVariable} (and {ApiKeyEnvVariable}), or pass --config <file>."),
            _ => throw new BenchmarkUsageException("providerType must be 'openai' (any OpenAI-compatible endpoint), 'anthropic' or 'lcw-gpt'.")
        };

        if (!Uri.TryCreate(config.BaseUrl?.Trim(), UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new BenchmarkUsageException("baseUrl must be an absolute http(s) URL.");
        }
        if (!string.IsNullOrEmpty(baseUri.UserInfo))
        {
            throw new BenchmarkUsageException("baseUrl must not contain credentials.");
        }
        if (string.IsNullOrWhiteSpace(config.ModelId))
        {
            throw new BenchmarkUsageException("modelId is required.");
        }

        var modelId = config.ModelId.Trim();
        var apiKey = ReadKey(config.ApiKeyEnv, baseUri.IsLoopback, getVariable);
        var provider = new LlmProviderConfig
        {
            Id = "benchmark-live",
            Name = "Benchmark live provider",
            Kind = kind,
            BaseUrl = config.BaseUrl!.Trim(),
            IsLocal = baseUri.IsLoopback,
            IsEnabled = true,
            DefaultModel = modelId,
            Models =
            [
                new LlmModelInfo
                {
                    Id = modelId,
                    DisplayName = modelId,
                    ProviderId = "benchmark-live",
                    ContextWindow = config.ContextWindow is > 0 ? config.ContextWindow.Value : 128_000,
                    MaxOutputTokens = config.MaxOutputTokens is > 0 ? config.MaxOutputTokens.Value : 8192,
                    SupportsTools = true,
                    InputPricePerMTok = config.InputPricePerMTok,
                    OutputPricePerMTok = config.OutputPricePerMTok,
                    CachedInputPricePerMTok = config.CachedInputPricePerMTok,
                    CacheWriteInputPricePerMTok = config.CacheWriteInputPricePerMTok
                }
            ]
        };

        return new ModelTarget(provider, modelId, apiKey, label);
    }

    private static string ReadKey(string? variableName, bool isLoopback, Func<string, string?> getVariable)
    {
        if (string.IsNullOrWhiteSpace(variableName))
        {
            if (isLoopback)
            {
                return string.Empty;
            }
            throw new BenchmarkUsageException(
                "apiKeyEnv is required for a remote provider: the NAME of the environment variable that holds the API key.");
        }

        // The value is never echoed: somebody may have pasted the key where the variable name belongs.
        if (!EnvironmentVariableName().IsMatch(variableName.Trim()))
        {
            throw new BenchmarkUsageException(
                "apiKeyEnv must be the NAME of an environment variable (letters, digits, '_'), not the key itself.");
        }

        var key = getVariable(variableName.Trim());
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new BenchmarkUsageException("The environment variable named by apiKeyEnv is not set or is empty.");
        }
        return key.Trim();
    }

    private static decimal? ParseDecimal(string? text, string variable)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : throw new BenchmarkUsageException($"{variable} must be a non-negative number.");
    }

    private static int? ParseInt(string? text, string variable)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : throw new BenchmarkUsageException($"{variable} must be a positive integer.");
    }
}
