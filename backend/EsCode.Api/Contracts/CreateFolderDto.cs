using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record CreateFolderDto(string WorkspacePath, string Path);
