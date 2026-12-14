using EsCode.Benchmarks.Definitions;

namespace EsCode.Benchmarks.Running;

/// <summary>What observers of a run (tests) get to see about the task run in progress.</summary>
/// <param name="ScriptedClient">Scripted mode: the scripted model, with everything the agent sent to it.</param>
public sealed record TaskRunContext(
    BenchmarkTask Task,
    ScriptedScenario? Scenario,
    BenchmarkSandbox Sandbox,
    ScriptedLlmClient? ScriptedClient);
