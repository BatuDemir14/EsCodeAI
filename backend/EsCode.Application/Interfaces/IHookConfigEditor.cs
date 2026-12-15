using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Writes single hook entries into the user's <c>hooks.json</c> or a workspace's <c>.escode/hooks.json</c> on the
/// user's behalf (the settings UI). A changed workspace file loses its approval like any other edit, so its hooks
/// stay off until the user approves the new content.
/// </summary>
public interface IHookConfigEditor
{
    /// <summary>Adds the hook, or replaces the one with <paramref name="replaceKey"/>.</summary>
    /// <param name="source"><see cref="HookSources.User"/> or <see cref="HookSources.Workspace"/>.</param>
    HookEditResult Save(string source, string? workspaceRoot, string? replaceKey, HookEntryInput input);

    /// <summary>Removes the hook with <paramref name="key"/> from the file of <paramref name="source"/>.</summary>
    HookEditResult Delete(string source, string? workspaceRoot, string key);
}
