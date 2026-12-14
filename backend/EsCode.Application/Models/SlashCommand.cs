namespace EsCode.Application.Models;

/// <summary>
/// A slash command whose text is sent to the model as the user's prompt (<c>/name arguments</c>). Built-in
/// prompt commands come from EsCode; custom ones from <c>.escode/commands/*.md</c> in a workspace root or
/// <c>commands/*.md</c> in the application data directory. Commands that only drive the app (<c>/clear</c>,
/// <c>/compact</c>, ...) live in the desktop app and never reach the backend.
/// </summary>
/// <param name="Source"><c>builtin</c>, <c>workspace</c> or <c>user</c>.</param>
/// <param name="ModeId">Optional mode the command asks for; applied only if it grants no more than the chosen mode.</param>
/// <param name="ModelId">Optional model the command asks for; applied only if an enabled provider offers it.</param>
/// <param name="Template">Prompt text; <c>$ARGUMENTS</c> is replaced by what the user typed after the name.</param>
public sealed record SlashCommand(
    string Name,
    string Description,
    string Source,
    string? ModeId,
    string? ModelId,
    string Template)
{
    public const string BuiltInSource = "builtin";
    public const string WorkspaceSource = "workspace";
    public const string UserSource = "user";
    public const string ArgumentsPlaceholder = "$ARGUMENTS";

    public bool AcceptsArguments => Template.Contains(ArgumentsPlaceholder, StringComparison.Ordinal);

    /// <summary>
    /// True for a workspace command whose name a user command already has: the user's command keeps the name and
    /// this one is only reachable as <c>/workspace:name</c>.
    /// </summary>
    public bool Shadowed { get; init; }

    /// <summary>What the user types after <c>/</c>: the name, or <c>workspace:name</c> for a shadowed command.</summary>
    public string InvocationName => Shadowed ? $"{WorkspaceSource}:{Name}" : Name;
}
