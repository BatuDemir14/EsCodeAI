using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ICodeVerificationService
{
    Task<VerificationResult> VerifyChangesAsync(
        string workspaceRoot,
        IReadOnlyList<PendingDiffChange> changes,
        AppSettings settings,
        string? sessionId = null,
        CancellationToken ct = default);
}
