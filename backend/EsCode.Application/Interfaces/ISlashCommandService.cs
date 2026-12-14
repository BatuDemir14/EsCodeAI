using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Finds the prompt slash commands of a workspace and expands a prompt that invokes one.</summary>
public interface ISlashCommandService
{
    /// <summary>Built-in prompt commands plus the custom ones of the user and of the given workspace roots.</summary>
    SlashCommandCatalog Load(IReadOnlyList<string> workspaceRoots);

    /// <summary>
    /// The invocation when <paramref name="prompt"/> starts with <c>/name</c> of a known prompt command; null for
    /// any other text (an unknown <c>/word</c> is ordinary text).
    /// </summary>
    SlashCommandInvocation? TryExpand(string? prompt, IReadOnlyList<string> workspaceRoots);
}
