using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

public sealed record DiagnosticsSnapshotDto(string WorkspacePath, IReadOnlyList<FileDiagnostics> Files);
