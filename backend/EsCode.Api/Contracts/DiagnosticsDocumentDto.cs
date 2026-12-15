namespace EsCode.Api.Contracts;

/// <summary>A file the editor opened or saved: <c>Path</c> is relative to the root folder <c>WorkspacePath</c>.</summary>
public sealed record DiagnosticsDocumentDto(string WorkspacePath, string Path);
