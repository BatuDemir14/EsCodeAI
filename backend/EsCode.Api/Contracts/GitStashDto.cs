using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

public sealed record GitStashDto(string WorkspacePath, string? Message = null);
