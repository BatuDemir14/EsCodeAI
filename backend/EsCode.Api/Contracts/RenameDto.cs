using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record RenameDto(string WorkspacePath, string OldPath, string NewPath);
