namespace EsCode.Application.Models;

/// <summary>The hook files of the user and of every workspace root, with the keys of the disabled hooks.</summary>
public sealed record HookCatalog(IReadOnlyList<HookFileStatus> Files, IReadOnlySet<string> DisabledKeys)
{
    public static HookCatalog Empty { get; } = new([], new HashSet<string>());

    public bool IsEnabled(HookDefinition hook) => !DisabledKeys.Contains(hook.Key);
}
