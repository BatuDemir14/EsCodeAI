namespace EsCode.Application.Models;

/// <summary>A short excerpt of another open editor tab, sent as context for an inline completion.</summary>
public sealed record InlineCompletionSnippet(string FilePath, string Content);
