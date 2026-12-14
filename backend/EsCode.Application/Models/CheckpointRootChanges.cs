namespace EsCode.Application.Models;

/// <summary>What a restore changes (or changed) in one workspace root.</summary>
public sealed record CheckpointRootChanges(
    string RootName,
    string RootPath,
    IReadOnlyList<CheckpointFileChange> Files,
    IReadOnlyList<CheckpointSkippedFile> Skipped);
