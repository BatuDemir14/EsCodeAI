using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record GenerateCommitMsgDto(string WorkspacePath, string? ProviderId, string? ModelId);
