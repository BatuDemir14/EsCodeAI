namespace EsCode.Infrastructure.Checkpoints;

/// <summary>One entry of <c>git diff-tree --raw</c> between two snapshots.</summary>
/// <param name="Status">A (only in the newer side), D (only in the older side), M (content or mode differs), T (type differs).</param>
public sealed record ShadowRawChange(char Status, string OldMode, string NewMode, string NewSha, string Path)
{
    public const string GitLinkMode = "160000";
    public const string SymlinkMode = "120000";
    public const string ExecutableMode = "100755";
}
