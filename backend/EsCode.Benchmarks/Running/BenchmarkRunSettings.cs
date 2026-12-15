using EsCode.Application.Interfaces;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Verification;

namespace EsCode.Benchmarks.Running;

/// <summary>Everything a <see cref="BenchmarkRunner"/> needs for one run.</summary>
public sealed record BenchmarkRunSettings
{
    public required BenchmarkMode Mode { get; init; }

    public required IReadOnlyList<BenchmarkTask> Tasks { get; init; }

    /// <summary>The model of the run. Scripted mode uses <see cref="ModelTarget.Scripted"/>.</summary>
    public required ModelTarget Target { get; init; }

    /// <summary>
    /// Whether code the agent wrote may be executed: by the agent's own commands (<c>node x.js</c>) and by
    /// the hidden verification, which imports the agent's files. Off by default. Such code runs unsandboxed,
    /// as the current user. When off, those commands are denied and counted as "approval needed", and the
    /// verification is not run.
    /// </summary>
    public bool AllowAgentCode { get; init; }

    public string Language { get; init; } = BenchmarkTask.DefaultLanguage;

    public ToolchainLocator Toolchains { get; init; } = new();

    public ReportSanitizer Sanitizer { get; init; } = new();

    public BenchmarkRunHooks Hooks { get; init; } = new();

    /// <summary>When set, the workspace of every task is copied here (without the hidden verification files).</summary>
    public string? KeepWorkspacesDirectory { get; init; }

    /// <summary>Live mode only: replaces the real provider client (tests).</summary>
    public Func<BenchmarkTask, ILlmClient>? LiveClientOverride { get; init; }

    /// <summary>Progress lines; they are sanitized before they are passed here.</summary>
    public Action<string>? Log { get; init; }
}
