namespace EsCode.Api.Contracts;

/// <summary>A prompt slash command as the command menu shows it. The command text itself is never returned.</summary>
/// <param name="Name">What to type after <c>/</c> (<c>workspace:name</c> for a shadowed command).</param>
/// <param name="ShadowedBy">For a workspace command hidden by a user command of the same name: <c>user</c>.</param>
public sealed record SlashCommandDto(
    string Name,
    string Description,
    string Source,
    string? Mode,
    string? Model,
    bool AcceptsArguments,
    string? ShadowedBy = null);
