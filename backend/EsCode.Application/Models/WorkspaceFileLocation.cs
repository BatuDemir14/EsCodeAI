using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>A validated path inside one workspace root.</summary>
/// <param name="Root">The root that contains the path.</param>
/// <param name="RelativePath">Path relative to the root with forward slashes; empty for the root itself.</param>
/// <param name="FullPath">Canonical absolute path, guaranteed to be inside <paramref name="Root"/>.</param>
/// <param name="WorkspaceId">Id of the workspace the root belongs to.</param>
/// <param name="IsMultiRoot">True when the workspace has more than one root, so addresses need the root prefix.</param>
public sealed record WorkspaceFileLocation(
    WorkspaceRoot Root,
    string RelativePath,
    string FullPath,
    string? WorkspaceId = null,
    bool IsMultiRoot = false)
{
    /// <summary>How the path is shown to the model and the user: <c>root:relative/path</c>, or just the relative path in a single-root workspace.</summary>
    public string Address => IsMultiRoot ? $"{Root.Name}:{RelativePath}" : RelativePath;
}
