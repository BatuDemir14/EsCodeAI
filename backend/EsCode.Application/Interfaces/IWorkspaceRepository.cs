using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Stored workspaces and their roots.</summary>
public interface IWorkspaceRepository
{
    Task<List<Workspace>> GetAllAsync(CancellationToken ct = default);
    Task<Workspace?> GetAsync(string workspaceId, CancellationToken ct = default);

    /// <summary>Creates a workspace over the given folders. Every folder must exist.</summary>
    Task<Workspace> CreateAsync(string? name, IReadOnlyList<string> rootPaths, CancellationToken ct = default);

    /// <summary>Deletes the workspace record and unbinds its chat sessions. Files on disk are not touched.</summary>
    Task<bool> DeleteAsync(string workspaceId, CancellationToken ct = default);

    /// <summary>Adds a folder to the workspace; the root name defaults to the folder name and is made unique.</summary>
    Task<Workspace> AddRootAsync(string workspaceId, string path, string? name = null, CancellationToken ct = default);

    Task<Workspace> RemoveRootAsync(string workspaceId, string rootId, CancellationToken ct = default);

    /// <summary>
    /// Returns the single-root workspace for a folder, creating it when missing. This is how requests that
    /// still send a plain folder path are mapped to a workspace.
    /// </summary>
    Task<Workspace> GetOrCreateForPathAsync(string path, CancellationToken ct = default);
}
