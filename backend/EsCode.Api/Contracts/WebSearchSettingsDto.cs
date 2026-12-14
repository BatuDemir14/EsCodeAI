namespace EsCode.Api.Contracts;

/// <summary>
/// Web search settings as the app sees them. <c>Provider</c> is <c>none</c>, <c>brave</c> or <c>tavily</c>;
/// <c>ProvidersWithKey</c> says which providers have a saved key. A key is never returned, not even masked.
/// </summary>
public sealed record WebSearchSettingsDto(
    string Provider,
    bool Enabled,
    IReadOnlyList<string> ProvidersWithKey,
    IReadOnlyList<string> AvailableProviders);
