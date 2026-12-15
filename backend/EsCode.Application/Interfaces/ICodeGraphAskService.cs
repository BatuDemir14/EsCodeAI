using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Answers questions about the code graph ("bu servis nereye bağlı, ne yapıyor?") with the chosen model,
/// grounded in the index: the sub-graph around the focus, its edges with file:line and redacted source snippets.
/// Read-only: it reads the index and files and calls the model; it never writes a file or runs a command.
/// </summary>
public interface ICodeGraphAskService
{
    Task<CodeGraphAskResponse> AskAsync(IReadOnlyList<WorkspaceRoot> roots, CodeGraphAskRequest request, CancellationToken ct = default);
}
