using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>Outcome of starting, applying, keeping or discarding a background job; <see cref="Message"/> is shown to the user.</summary>
public sealed record BackgroundJobActionResult(
    BackgroundJobActionStatus Status,
    string Message,
    AgentJob? Job = null,
    IReadOnlyList<string>? ConflictingFiles = null)
{
    public bool Success => Status == BackgroundJobActionStatus.Ok;

    public static BackgroundJobActionResult Ok(AgentJob job, string message) => new(BackgroundJobActionStatus.Ok, message, job);

    public static BackgroundJobActionResult NotFound() => new(BackgroundJobActionStatus.NotFound, "İş bulunamadı.");

    public static BackgroundJobActionResult Invalid(string message, AgentJob? job = null) => new(BackgroundJobActionStatus.InvalidState, message, job);

    public static BackgroundJobActionResult Refused(string message, AgentJob? job = null) => new(BackgroundJobActionStatus.Refused, message, job);
}
