namespace EsCode.Api.Infrastructure;

/// <summary>Error body shared by every endpoint: <c>{ "error": "..." }</c>.</summary>
public sealed record ApiError(string Error);
