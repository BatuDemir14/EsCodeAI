using System.Security.Cryptography;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Infrastructure.Mcp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Infrastructure.Observability;

/// <summary>
/// The secret values the app stores, for redaction only: provider API keys, web search keys, every environment
/// and header value of the user's MCP servers, and hook environment values whose name marks them as secret
/// (<c>*_KEY</c>, <c>*TOKEN*</c>, <c>*SECRET*</c>, <c>*PASSWORD*</c>…). A source that cannot be read is skipped;
/// the pattern rules of the redactor still apply.
/// </summary>
internal sealed partial class AppSecretSource : IKnownSecretSource
{
    private readonly ISettingsService _settings;
    private readonly IWebSearchSettingsStore _webSearch;
    private readonly McpUserServerStore _mcp;
    private readonly IHookCatalogService _hooks;
    private readonly ILogger<AppSecretSource> _logger;

    public AppSecretSource(
        ISettingsService settings,
        IWebSearchSettingsStore webSearch,
        McpUserServerStore mcp,
        IHookCatalogService hooks,
        ILogger<AppSecretSource>? logger = null)
    {
        _settings = settings;
        _webSearch = webSearch;
        _mcp = mcp;
        _hooks = hooks;
        _logger = logger ?? NullLogger<AppSecretSource>.Instance;
    }

    public async Task<IReadOnlyCollection<string>> GetSecretValuesAsync(IReadOnlyList<string> workspaceRoots, CancellationToken ct = default)
    {
        var values = new List<string>();
        await TryAddAsync(values, "provider keys", async () =>
        {
            var list = new List<string>();
            foreach (var provider in await _settings.GetProvidersAsync(ct))
            {
                if (provider.HasApiKey) list.Add(await _settings.GetDecryptedApiKeyAsync(provider.Id, ct));
            }
            return list;
        });
        await TryAddAsync(values, "web search keys", () =>
            Task.FromResult(WebSearchProviderIds.All.Select(_webSearch.GetApiKey).ToList()));
        await TryAddAsync(values, "MCP secrets", async () =>
            (await _mcp.LoadDefinitionsAsync(ct)).SelectMany(d => d.Env.Values.Concat(d.Headers.Values).Concat(BearerValues(d.Headers.Values))).ToList());
        await TryAddAsync(values, "hook secrets", () => Task.FromResult(
            _hooks.Load(workspaceRoots).Files
                .SelectMany(f => f.Hooks)
                .SelectMany(h => h.Env)
                .Where(kv => SecretName().IsMatch(kv.Key))
                .Select(kv => kv.Value)
                .ToList()));
        return values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>"Bearer abc" header values: the credential alone is a secret too.</summary>
    private static IEnumerable<string> BearerValues(IEnumerable<string> headerValues) =>
        headerValues.Select(v => v.Trim()).Where(v => v.Contains(' ', StringComparison.Ordinal)).Select(v => v[(v.LastIndexOf(' ') + 1)..]);

    private async Task TryAddAsync(List<string> values, string what, Func<Task<List<string>>> read)
    {
        try
        {
            values.AddRange(await read());
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or InvalidOperationException or UnauthorizedAccessException or FormatException)
        {
            _logger.LogWarning("Export redaction could not read {What}: {Error}", what, ex.Message);
        }
    }

    [GeneratedRegex(@"(?i)(key|token|secret|passw(or)?d|pwd|credential|auth)", RegexOptions.CultureInvariant)]
    private static partial Regex SecretName();
}
