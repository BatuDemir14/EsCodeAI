using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <param name="DisplayJson">
/// Optional structured form of the result for the app to render (for example the graph of <c>code_graph</c>).
/// It is shown to the user and stored with the tool call, and is never sent to the model: the model only
/// reads <paramref name="Output"/>.
/// </param>
public sealed record ToolExecutionResult(
    bool Allowed,
    bool Success,
    string Output,
    PendingDiffChange? CreatedDiff = null,
    List<PendingDiffChange>? CreatedDiffs = null,
    string? DisplayJson = null);
