using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IGitService
{
    Task<GitStatusSummary> GetStatusAsync(string workspaceRoot, CancellationToken ct = default);
    Task<string> GetDiffAsync(string workspaceRoot, string? relativePath = null, bool staged = false, CancellationToken ct = default);

    /// <summary>
    /// The file as git has it, for the left side of a diff view: the staged (index) version for unstaged changes, the
    /// HEAD version for staged ones. Empty when git has no such version (a new file).
    /// </summary>
    Task<string> GetFileAtBaseAsync(string workspaceRoot, string relativePath, bool staged, CancellationToken ct = default);
    Task StageAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task StageAllAsync(string workspaceRoot, CancellationToken ct = default);
    Task UnstageAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task DiscardChangesAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task<(bool Success, string Output)> CommitAsync(string workspaceRoot, string message, CancellationToken ct = default);
    Task<(bool Success, string Output)> CheckoutBranchAsync(string workspaceRoot, string branchName, bool createNew, CancellationToken ct = default);
    Task<(bool Success, string Output)> PushAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> PullAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> FetchAsync(string workspaceRoot, CancellationToken ct = default);
    Task<string> GetRemoteUrlAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> SetRemoteAsync(string workspaceRoot, string remoteUrl, CancellationToken ct = default);
    Task<(bool Success, string Output)> StashAsync(string workspaceRoot, string? message = null, CancellationToken ct = default);
    Task<(bool Success, string Output)> StashPopAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> InitRepoAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> CreateWorktreeAsync(string workspaceRoot, string worktreePath, string branchName, CancellationToken ct = default);
    Task<(bool Success, string Output)> RemoveWorktreeAsync(string workspaceRoot, string worktreePath, CancellationToken ct = default);
}
