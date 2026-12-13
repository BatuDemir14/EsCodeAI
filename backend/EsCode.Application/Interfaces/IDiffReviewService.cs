using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IDiffReviewService
{
    Task<PendingDiffChange> ProposeFileChangeAsync(
        string workspaceRoot,
        string relativePath,
        string newContent,
        bool applyToDiskWithCheckpoint,
        string? sessionId = null,
        CancellationToken ct = default);
    Task<List<PendingDiffChange>> GetDiffsAsync(string? workspaceRoot = null, DiffReviewStatus? status = null, CancellationToken ct = default);
    Task<PendingDiffChange> AcceptDiffAsync(string diffId, CancellationToken ct = default);
    Task<PendingDiffChange> RejectDiffAsync(string diffId, CancellationToken ct = default);
    Task<int> AcceptAllAsync(string workspaceRoot, CancellationToken ct = default);
    Task<int> RejectAllAsync(string workspaceRoot, CancellationToken ct = default);
    string GenerateUnifiedDiff(string relativePath, string originalContent, string newContent, out int added, out int removed);
}
