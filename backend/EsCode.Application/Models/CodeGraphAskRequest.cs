namespace EsCode.Application.Models;

/// <summary>
/// A question about the code graph. The graph it is answered from starts at <paramref name="NodeId"/> (a file
/// selected in the view, <c>rootName:path</c>) or else at <paramref name="Query"/> (the search on screen), with
/// the view's <paramref name="Depth"/> and <paramref name="Direction"/>. <paramref name="ProviderId"/> and
/// <paramref name="ModelId"/> pick the model (empty: the default one). <paramref name="History"/> holds the
/// last questions of the panel for follow-ups.
/// </summary>
public sealed record CodeGraphAskRequest(
    string Question,
    string? NodeId = null,
    string? Query = null,
    int Depth = CodeGraphQuery.DefaultDepth,
    string Direction = CodeGraphQuery.DirectionBoth,
    string? ProviderId = null,
    string? ModelId = null,
    IReadOnlyList<CodeGraphAskTurn>? History = null);
