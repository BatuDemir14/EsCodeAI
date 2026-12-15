namespace EsCode.Application.Models;

/// <summary>
/// A change streamed to the editor: new diagnostics of one file (<c>type = "diagnostics"</c>; an empty list clears
/// the file) or new server states of a root (<c>type = "status"</c>).
/// </summary>
public sealed record DiagnosticsChange(
    string Type,
    string WorkspacePath,
    string? Path = null,
    IReadOnlyList<DiagnosticEntry>? Diagnostics = null,
    IReadOnlyList<LanguageServerStatusInfo>? Servers = null)
{
    public const string DiagnosticsType = "diagnostics";
    public const string StatusType = "status";
}
