namespace EsCode.Tests.Api;

/// <summary>Tests that change process-wide environment variables run alone, not next to other test classes.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    public const string Name = "ProcessEnvironment";
}
