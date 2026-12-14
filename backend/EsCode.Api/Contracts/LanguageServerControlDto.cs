namespace EsCode.Api.Contracts;

/// <summary>Start or stop the language server(s) of a root folder; a stop without a language stops all of them.</summary>
public sealed record LanguageServerControlDto(string WorkspacePath, string? Language = null);
