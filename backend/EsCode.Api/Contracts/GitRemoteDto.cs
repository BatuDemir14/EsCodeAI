using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record GitRemoteDto(string WorkspacePath, string RemoteUrl);
