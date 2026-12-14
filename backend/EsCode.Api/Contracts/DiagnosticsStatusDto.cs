using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

public sealed record DiagnosticsStatusDto(string WorkspacePath, IReadOnlyList<LanguageServerStatusInfo> Servers);
