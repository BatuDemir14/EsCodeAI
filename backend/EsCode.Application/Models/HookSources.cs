namespace EsCode.Application.Models;

/// <summary>Where a hook definition came from.</summary>
public static class HookSources
{
    /// <summary><c>hooks.json</c> in the application data directory: written by the user, trusted.</summary>
    public const string User = "user";

    /// <summary><c>.escode/hooks.json</c> in a workspace root: project content, runs only after explicit approval.</summary>
    public const string Workspace = "workspace";
}
