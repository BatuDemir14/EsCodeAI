using EsCode.Domain.Entities;

namespace EsCode.Api.Contracts;

/// <summary>Answer of a background-job action: what happened, the job afterwards and, after a conflict, the conflicting files.</summary>
public sealed record BackgroundJobActionResponse(bool Success, string Message, AgentJob? Job, IReadOnlyList<string> ConflictingFiles);
