using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>The checkpoints of a session, oldest first, and whether the feature works on this machine.</summary>
public sealed record CheckpointListResult(bool Available, string? UnavailableReason, IReadOnlyList<Checkpoint> Checkpoints);
