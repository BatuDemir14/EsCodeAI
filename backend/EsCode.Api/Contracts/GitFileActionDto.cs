using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record GitFileActionDto(string WorkspacePath, string Path);
