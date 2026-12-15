namespace EsCode.Infrastructure.Worktrees;

/// <summary>One driver named in a <c>.gitattributes</c> line: <c>filter</c>, <c>diff</c>, <c>merge</c> or <c>working-tree-encoding</c>.</summary>
public sealed record GitAttributeAssignment(string File, int Line, string Kind, string Name, string Text);
