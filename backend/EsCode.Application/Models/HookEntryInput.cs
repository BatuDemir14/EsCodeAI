namespace EsCode.Application.Models;

/// <summary>
/// A hook as the editor (settings UI or the agent's <c>save_hook</c> tool) describes it, before it is written to a
/// <c>hooks.json</c> file. It is validated by <see cref="Services.Hooks.HookConfigParser"/> like any loaded entry.
/// </summary>
public sealed record HookEntryInput(
    string Event,
    string? Matcher,
    string Command,
    IReadOnlyList<string>? Args = null,
    bool Shell = false,
    string? Cwd = null,
    int? TimeoutSeconds = null,
    IReadOnlyDictionary<string, string>? Env = null);
