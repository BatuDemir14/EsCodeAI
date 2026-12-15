using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

/// <summary>
/// A question about the code graph of a folder (<c>WorkspacePath</c>) or a stored workspace (<c>WorkspaceId</c>).
/// See <see cref="CodeGraphAskRequest"/> for the other fields.
/// </summary>
public sealed record CodeGraphAskDto(
    string? WorkspacePath,
    string? WorkspaceId,
    string? Question,
    string? NodeId,
    string? Query,
    int? Depth,
    string? Direction,
    string? ProviderId,
    string? ModelId,
    List<CodeGraphAskTurn>? History,
    string? ContinueFrom = null);
