namespace EsCode.Application.Models;

/// <summary>
/// The text around the editor cursor. The client sends at most the last 150 lines before the cursor and the
/// first 50 after it; the server trims again (lines and characters) before anything reaches the model.
/// </summary>
/// <param name="FilePath">Path of the file as the editor shows it (used for the secret-file check and the prompt).</param>
/// <param name="Language">Editor language id, e.g. "typescript"; optional.</param>
/// <param name="Prefix">Text before the cursor.</param>
/// <param name="Suffix">Text after the cursor.</param>
/// <param name="OpenTabSnippets">Optional short excerpts of other open editor tabs, for context only.</param>
public sealed record InlineCompletionRequest(
    string FilePath,
    string? Language,
    string Prefix,
    string Suffix,
    List<InlineCompletionSnippet>? OpenTabSnippets = null);
