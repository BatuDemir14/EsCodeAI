namespace EsCode.Infrastructure.Checkpoints;

/// <summary>One file a restore will touch. <paramref name="Mode"/> and <paramref name="Sha"/> describe the checkpoint's version (empty for a deletion).</summary>
public sealed record PlannedFile(string Path, string Change, string Mode, string Sha);
