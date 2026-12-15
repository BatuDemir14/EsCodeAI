namespace EsCode.Application.Models;

/// <summary>
/// What a graph question is answered from: <paramref name="Text"/> (files with short handles <c>N1</c>…, edges
/// with file:line, source snippets) and the handle → node id map the answer parser resolves references with.
/// <paramref name="SkippedSecretFiles"/> lists files whose content was withheld (secret or ignored);
/// <paramref name="Truncated"/> is true when a limit left files, edges or source out.
/// </summary>
public sealed record CodeGraphAskContext(
    string Text,
    IReadOnlyDictionary<string, string> Handles,
    IReadOnlyList<string> NodeIds,
    int EdgeCount,
    IReadOnlyList<CodeGraphAskSnippet> Snippets,
    IReadOnlyList<string> SkippedSecretFiles,
    bool Truncated);
