using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record GitBranchDto(string WorkspacePath, string BranchName, bool CreateNew);
