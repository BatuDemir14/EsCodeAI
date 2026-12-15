namespace EsCode.Domain.Models;

/// <summary>One entry of <c>git stash list</c>, newest first.</summary>
public sealed class GitStashEntry
{
    /// <summary>The stash reference, e.g. <c>stash@{0}</c>.</summary>
    public string Ref { get; set; } = string.Empty;
    public int Index { get; set; }
    public string Message { get; set; } = string.Empty;

    /// <summary>The branch the stash was made on (empty when git did not record one).</summary>
    public string Branch { get; set; } = string.Empty;
    public string RelativeDate { get; set; } = string.Empty;
}
