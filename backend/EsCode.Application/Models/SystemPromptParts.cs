namespace EsCode.Application.Models;

/// <summary>
/// The system prompt split for prompt caching: <see cref="Stable"/> (mode instructions, workspace header,
/// coding rules, project rules) is identical on every turn of a session, <see cref="PerTurn"/> (skills invoked
/// by this prompt) is not and always comes after it.
/// </summary>
public sealed record SystemPromptParts(string Stable, string PerTurn, ProjectRules ProjectRules)
{
    public string Full => Stable + PerTurn;
}
