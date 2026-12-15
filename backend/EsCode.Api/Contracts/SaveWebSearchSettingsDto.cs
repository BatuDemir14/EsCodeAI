namespace EsCode.Api.Contracts;

/// <summary>
/// Saves the web search provider. <c>ApiKey</c>: null keeps the saved key of that provider, an empty string
/// removes it, any other value replaces it.
/// </summary>
public sealed record SaveWebSearchSettingsDto(string Provider, string? ApiKey);
