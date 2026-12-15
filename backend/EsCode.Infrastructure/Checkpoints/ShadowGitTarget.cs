namespace EsCode.Infrastructure.Checkpoints;

/// <summary>The repository a shadow Git command runs against. Every part is passed explicitly; nothing is discovered.</summary>
/// <param name="GitDir">The shadow repository (never a project's own <c>.git</c>).</param>
/// <param name="WorkTree">Folder Git reads files from or writes files to; null for commands that only touch objects.</param>
/// <param name="IndexFile">Index to use; defaults to the shadow repository's own.</param>
public sealed record ShadowGitTarget(string GitDir, string? WorkTree = null, string? IndexFile = null);
