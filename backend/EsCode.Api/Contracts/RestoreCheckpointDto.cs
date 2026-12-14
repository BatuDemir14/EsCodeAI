namespace EsCode.Api.Contracts;

/// <param name="Mode"><c>files</c> (default) restores files only; <c>filesAndChat</c> also deletes the checkpoint's message and all later ones.</param>
public sealed record RestoreCheckpointDto(string? Mode = null);
