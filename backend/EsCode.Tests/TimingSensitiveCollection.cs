namespace EsCode.Tests;

/// <summary>
/// Tests that assert wall-clock bounds. xUnit runs a collection with parallelisation disabled on its own, after
/// the parallel collections, so the measured times are not inflated by the rest of the suite running alongside.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingSensitiveCollection
{
    public const string Name = "Timing-sensitive";
}
