using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Loads the user's and the workspace's hook files and keeps the approvals of workspace hooks.</summary>
public interface IHookCatalogService
{
    /// <summary>
    /// Reads <c>&lt;data dir&gt;/hooks.json</c> and <c>.escode/hooks.json</c> of every root. A stored approval whose
    /// fingerprint no longer matches the file is removed here, so a changed file always needs a new approval.
    /// </summary>
    HookCatalog Load(IReadOnlyList<string> workspaceRoots);

    /// <summary>Approves the workspace file of <paramref name="workspaceRoot"/> if its content still has <paramref name="fingerprint"/>.</summary>
    bool Approve(string workspaceRoot, string fingerprint);

    /// <summary>Withdraws the approval of the workspace file of <paramref name="workspaceRoot"/>.</summary>
    void Revoke(string workspaceRoot);

    /// <summary>Turns one hook (by <see cref="HookDefinition.Key"/>) on or off.</summary>
    void SetEnabled(string hookKey, bool enabled);
}
