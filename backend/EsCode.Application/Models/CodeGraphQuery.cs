namespace EsCode.Application.Models;

/// <summary>
/// A sub-graph request over the indexes of a workspace. Either <paramref name="Text"/> (a concept or symbol,
/// matched against symbol names and file paths) or <paramref name="NodeId"/> (<c>rootName:path</c> of one
/// file, used to expand a node) names where the graph starts. Depth and node count are clamped to the limits
/// below, so a query can never return an unbounded graph.
/// </summary>
public sealed record CodeGraphQuery(
    string? Text,
    string? NodeId = null,
    int Depth = CodeGraphQuery.DefaultDepth,
    int MaxNodes = CodeGraphQuery.DefaultMaxNodes,
    string Direction = CodeGraphQuery.DirectionBoth)
{
    public const int DefaultDepth = 2;
    public const int MaxDepth = 4;
    public const int DefaultMaxNodes = 60;
    public const int MaxNodesLimit = 300;

    /// <summary>At most this many files are taken as starting points of a text query.</summary>
    public const int MaxSeeds = 8;

    public const string DirectionBoth = "both";

    /// <summary>Only what the starting points depend on (outgoing edges).</summary>
    public const string DirectionDependencies = "dependencies";

    /// <summary>Only what depends on the starting points (incoming edges).</summary>
    public const string DirectionDependents = "dependents";

    public int EffectiveDepth => Math.Clamp(Depth, 1, MaxDepth);

    public int EffectiveMaxNodes => Math.Clamp(MaxNodes, 1, MaxNodesLimit);

    public bool FollowsDependencies => !string.Equals(Direction, DirectionDependents, StringComparison.OrdinalIgnoreCase);

    public bool FollowsDependents => !string.Equals(Direction, DirectionDependencies, StringComparison.OrdinalIgnoreCase);
}
