using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record GitCommitDto(string WorkspacePath, string Message);
