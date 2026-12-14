using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>Outcome of the snapshot taken before a turn: a checkpoint, or nothing with an optional notice for the user.</summary>
/// <param name="Checkpoint">Null when no snapshot was taken (no folder open, Git missing, snapshot failed).</param>
/// <param name="Notice">Short user-facing text explaining why the turn runs without a checkpoint; null when there is nothing to say.</param>
public sealed record CheckpointCaptureResult(Checkpoint? Checkpoint = null, string? Notice = null);
