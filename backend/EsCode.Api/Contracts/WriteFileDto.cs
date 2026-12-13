using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record WriteFileDto(string WorkspacePath, string Path, string Content);
