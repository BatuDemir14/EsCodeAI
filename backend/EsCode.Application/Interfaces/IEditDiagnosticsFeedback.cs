using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>Collects language-server errors for the files a tool call just wrote, for the tool's result.</summary>
public interface IEditDiagnosticsFeedback
{
    /// <summary>
    /// Text to append to the tool result, or null when there is nothing to say (no server for these files, not
    /// allowed to start one, or no answer within the time limit).
    /// </summary>
    Task<string?> DescribeAfterEditAsync(
        IReadOnlyList<PendingDiffChange> changes,
        ToolExecutionContext context,
        CancellationToken ct = default);
}
