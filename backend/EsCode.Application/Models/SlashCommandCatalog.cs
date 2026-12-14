namespace EsCode.Application.Models;

/// <summary>The prompt commands available for a workspace, sorted by name, plus the command files that were skipped.</summary>
public sealed record SlashCommandCatalog(IReadOnlyList<SlashCommand> Commands, IReadOnlyList<SlashCommandProblem> Problems)
{
    public SlashCommand? Find(string name) =>
        Commands.FirstOrDefault(c => string.Equals(c.InvocationName, name, StringComparison.OrdinalIgnoreCase));
}
