using EsCode.Application.Models.Observability;

namespace EsCode.Application.Interfaces;

/// <summary>Builds the redacted export (JSON and Markdown) of one chat session.</summary>
public interface ISessionExportService
{
    /// <summary>Null when the session does not exist.</summary>
    Task<SessionExportFiles?> ExportAsync(string sessionId, CancellationToken ct = default);
}
