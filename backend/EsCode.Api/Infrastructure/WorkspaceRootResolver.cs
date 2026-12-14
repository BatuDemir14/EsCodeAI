using EsCode.Api.Contracts;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Turns the target of a per-folder request into a folder path. A <c>workspaceId</c> is looked up in the
/// stored workspaces, so a request can only reach a folder that is one of that workspace's roots.
/// </summary>
public sealed class WorkspaceRootResolver
{
    private readonly IWorkspaceRepository _workspaces;

    public WorkspaceRootResolver(IWorkspaceRepository workspaces)
    {
        _workspaces = workspaces;
    }

    public Task<string> ResolvePathAsync(IRootTargetDto target, CancellationToken ct) =>
        ResolvePathAsync(target.WorkspacePath, target.WorkspaceId, target.RootId, ct);

    /// <exception cref="KeyNotFoundException">Unknown workspace or root id.</exception>
    /// <exception cref="ArgumentException">No folder named, or a multi-root workspace without a root id.</exception>
    public async Task<string> ResolvePathAsync(string? workspacePath, string? workspaceId, string? rootId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            return workspacePath ?? string.Empty;
        }

        var workspace = await LoadAsync(workspaceId, ct);
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            return (workspace.FindRootById(rootId)
                ?? throw new KeyNotFoundException($"Root '{rootId}' not found in workspace '{workspaceId}'.")).Path;
        }

        return workspace.Roots.Count switch
        {
            1 => workspace.Roots[0].Path,
            0 => throw new ArgumentException($"Workspace '{workspaceId}' has no roots."),
            _ => throw new ArgumentException(
                $"Workspace '{workspaceId}' has several roots ({string.Join(", ", workspace.Roots.Select(r => r.Name))}); pass rootId.")
        };
    }

    /// <exception cref="KeyNotFoundException">Unknown workspace id.</exception>
    public async Task<Workspace> LoadAsync(string? workspaceId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            throw new ArgumentException("workspaceId is required.");
        }

        return await _workspaces.GetAsync(workspaceId, ct)
            ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' not found.");
    }
}
