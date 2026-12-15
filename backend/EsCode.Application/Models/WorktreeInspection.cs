namespace EsCode.Application.Models;

/// <summary>
/// Whether a workspace root can host a background job in a worktree, and the repository facts needed to create one.
/// When <see cref="IsAvailable"/> is false, <see cref="Reason"/> says why (in Turkish, shown to the user).
/// </summary>
public sealed record WorktreeInspection(
    bool IsAvailable,
    string? Reason,
    string RepositoryRoot = "",
    string Prefix = "",
    string HeadCommit = "",
    string? CurrentBranch = null)
{
    public static WorktreeInspection Unavailable(string reason) => new(false, reason);
}
