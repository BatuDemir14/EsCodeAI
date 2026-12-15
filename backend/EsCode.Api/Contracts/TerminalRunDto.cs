using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record TerminalRunDto(string WorkspacePath, string Command, int TimeoutSeconds = 60);
