using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IToolHandler
{
    string Name { get; }
    string Description { get; }
    ToolPermissionFlags RequiredPermissions { get; }
    object ParametersSchema { get; }

    /// <summary>
    /// False while the tool cannot work because something it needs is not configured (for example
    /// <c>web_search</c> without a search provider); the broker then leaves it out of the model's tool list.
    /// </summary>
    bool IsAvailable => true;
    bool IsConcurrencySafe =>
        !RequiredPermissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
        !RequiredPermissions.HasFlag(ToolPermissionFlags.RunMutatingTerminal) &&
        !RequiredPermissions.HasFlag(ToolPermissionFlags.RunReadOnlyTerminal) &&
        !RequiredPermissions.HasFlag(ToolPermissionFlags.GitWrite);
    Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default);
}
