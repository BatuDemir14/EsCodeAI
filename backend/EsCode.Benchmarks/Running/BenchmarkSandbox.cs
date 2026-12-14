namespace EsCode.Benchmarks.Running;

/// <summary>The directories of one task run, all below the run's temp root.</summary>
/// <param name="Root">Folder of this task run.</param>
/// <param name="DataDirectory">Application data directory of this run (state database, key file, code index).</param>
/// <param name="Workspace">The folder the agent works in.</param>
/// <param name="ScratchDirectory">HOME / TEMP of the verification process.</param>
public sealed record BenchmarkSandbox(string Root, string DataDirectory, string Workspace, string ScratchDirectory)
{
    public string DatabasePath => Path.Combine(DataDirectory, "escode_state.db");
}
