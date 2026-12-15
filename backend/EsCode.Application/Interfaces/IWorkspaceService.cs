using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IWorkspaceService
{
    string ValidateAndResolvePath(string workspaceRoot, string relativeOrFullPath);

    /// <summary>
    /// Resolves a <c>root:relative/path</c> address against the roots of a workspace (the prefix is optional
    /// with a single root). Throws when the root is unknown or the path is inside no root.
    /// </summary>
    WorkspaceFileLocation ResolveLocation(Workspace workspace, string? address);
    Task<WorkspaceNode> GetWorkspaceTreeAsync(string workspaceRoot, CancellationToken ct = default);
    Task<string> ReadFileAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task WriteFileDirectAsync(string workspaceRoot, string relativePath, string content, CancellationToken ct = default);
    Task CreateDirectoryAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task DeletePathAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task RenamePathAsync(string workspaceRoot, string oldRelativePath, string newRelativePath, CancellationToken ct = default);
    Task<List<CodeSearchHit>> SearchInWorkspaceAsync(string workspaceRoot, string query, int maxResults = 60, CancellationToken ct = default);
    Task<List<CodeSearchHit>> SearchManyInWorkspaceAsync(string workspaceRoot, IReadOnlyList<string> queries, int maxResults = 30, CancellationToken ct = default);
    string ComputeSha256(string content);
}
