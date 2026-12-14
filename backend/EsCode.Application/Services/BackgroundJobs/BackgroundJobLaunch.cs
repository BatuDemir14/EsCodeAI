using EsCode.Domain.Entities;

namespace EsCode.Application.Services.BackgroundJobs;

/// <summary>A job waiting for (or holding) a slot, with what its turn needs beyond the stored job.</summary>
public sealed record BackgroundJobLaunch(AgentJob Job, string? ProviderId);
