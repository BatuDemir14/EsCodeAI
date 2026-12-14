using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record ToolExecutionResult(
    bool Allowed,
    bool Success,
    string Output,
    PendingDiffChange? CreatedDiff = null,
    List<PendingDiffChange>? CreatedDiffs = null);
