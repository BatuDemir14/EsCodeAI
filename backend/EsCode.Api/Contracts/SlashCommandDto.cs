namespace EsCode.Api.Contracts;

/// <summary>A prompt slash command as the command menu shows it. The command text itself is never returned.</summary>
public sealed record SlashCommandDto(
    string Name,
    string Description,
    string Source,
    string? Mode,
    string? Model,
    bool AcceptsArguments);
