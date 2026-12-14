using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Pricing;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Reporting;
using EsCode.Benchmarks.Verification;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// Runs one task: fresh data directory and workspace, the real agent loop under the task's caps and the
/// benchmark approval policy, then the hidden verification, then the record.
/// </summary>
public sealed class TaskRunner
{
    /// <summary>How long a cancelled turn may take to wind down before the runner stops waiting for it.</summary>
    private const int CancellationGraceSeconds = 20;

    private const int MaxListedFiles = 25;
    private const int MaxListedCommands = 5;

    private readonly BenchmarkRunRoot _runRoot;
    private readonly BenchmarkRunSettings _settings;

    public TaskRunner(BenchmarkRunRoot runRoot, BenchmarkRunSettings settings)
    {
        _runRoot = runRoot;
        _settings = settings;
    }

    public async Task<TaskResult> RunAsync(BenchmarkTask task, ScriptedScenario? scenario, CancellationToken ct = default)
    {
        var total = Stopwatch.StartNew();
        var toolchain = _settings.Toolchains.Find(task.Toolchain);
        if (toolchain is null)
        {
            return Finish(task, scenario, new TaskResult
            {
                Id = task.Id,
                Outcome = TaskResult.OutcomeSkipped,
                FailureCategory = FailureCategories.Skipped,
                Notes = [$"skipped: toolchain missing ({task.Toolchain})"]
            });
        }

        var limits = task.Limits.With(scenario?.Limits);
        var sandbox = _runRoot.CreateSandbox(scenario is null ? task.Id : $"{task.Id}-{scenario.Name}");
        _settings.Sanitizer.AddPath(sandbox.Workspace, "<workspace>");
        _settings.Sanitizer.AddPath(sandbox.Root, "<sandbox>");

        BenchmarkHost? host = null;
        TaskRunContext? context = null;
        using var monitor = new RunLimitsMonitor(limits, ct);
        try
        {
            DirectoryCopy.Copy(task.StarterDirectory, sandbox.Workspace);

            ILlmClient? client = scenario is not null
                ? new ScriptedLlmClient(scenario, task.ScriptedDirectory, Placeholders())
                : _settings.LiveClientOverride?.Invoke(task);
            var policy = BenchmarkApprovalPolicy.ForToolchain(task.Toolchain, _settings.AllowAgentCode);
            host = BenchmarkHost.Create(_runRoot.Path, sandbox, _settings.Target, monitor, client, policy);
            await host.ConfigureAsync(sandbox, _settings.Target, limits, ct);
            context = new TaskRunContext(task, scenario, sandbox, client as ScriptedLlmClient);

            var before = WorkspaceSnapshot.Capture(sandbox.Workspace);
            var responder = new ApprovalResponder(host.Get<ITerminalApprovalService>(), policy);
            var summary = new AgentTurnSummary();
            var agentClock = Stopwatch.StartNew();
            int turns = await RunTurnsAsync(host, task, context, limits, monitor, responder, summary);
            agentClock.Stop();

            _settings.Hooks.OnAgentFinished?.Invoke(context);
            var changed = WorkspaceSnapshot.Capture(sandbox.Workspace).ChangedSince(before);
            KeepWorkspace(task, scenario, sandbox);

            // The hidden verification imports and runs the agent's files, so it needs the same permission.
            var verification = _settings.AllowAgentCode
                ? await HiddenVerifier.RunAsync(task, toolchain, sandbox.Workspace, sandbox.ScratchDirectory, ct)
                : null;
            total.Stop();

            return Finish(task, scenario, BuildResult(
                task, monitor, responder, summary, verification, turns, changed, agentClock.ElapsedMilliseconds, total.ElapsedMilliseconds));
        }
        finally
        {
            if (context is not null)
            {
                _settings.Hooks.BeforeCleanup?.Invoke(context);
            }
            host?.Dispose();
            BenchmarkRunRoot.DeleteDirectory(sandbox.Root);
        }
    }

    private async Task<int> RunTurnsAsync(
        BenchmarkHost host,
        BenchmarkTask task,
        TaskRunContext context,
        BenchmarkLimits limits,
        RunLimitsMonitor monitor,
        ApprovalResponder responder,
        AgentTurnSummary summary)
    {
        var orchestrator = host.Get<IAgentOrchestrator>();
        var sessionId = "bench-" + Guid.NewGuid().ToString("N")[..12];
        int turns = 0;

        monitor.StartClock();
        using var approvals = responder.Attach(sessionId);
        foreach (var prompt in task.PromptsFor(_settings.Language))
        {
            if (turns >= limits.MaxTurns)
            {
                monitor.Trip(RunLimitsMonitor.TurnsCap);
                break;
            }

            turns++;
            var request = new ChatTurnRequest(
                sessionId,
                prompt,
                task.Mode,
                _settings.Target.Provider.Id,
                _settings.Target.ModelId,
                context.Sandbox.Workspace);
            await RunTurnAsync(orchestrator, request, monitor, summary, evt => _settings.Hooks.OnAgentEvent?.Invoke(context, evt));

            if (monitor.CapHit is not null || summary.StopReason != StopReasons.Completed)
            {
                break;
            }
        }

        return turns;
    }

    private static async Task RunTurnAsync(
        IAgentOrchestrator orchestrator,
        ChatTurnRequest request,
        RunLimitsMonitor monitor,
        AgentTurnSummary summary,
        Action<AgentStreamEvent> onEvent)
    {
        summary.BeginTurn();
        var consume = Task.Run(async () =>
        {
            await foreach (var evt in orchestrator.RunChatTurnAsync(request, monitor.Token))
            {
                if (evt.Type == "tool_start" && evt.Tool is not null)
                {
                    monitor.RecordToolCall(evt.Tool.ToolName);
                }
                summary.Observe(evt);
                onEvent(evt);
            }
        });

        try
        {
            await consume.WaitAsync(TimeSpan.FromSeconds(monitor.Limits.WallTimeSeconds + CancellationGraceSeconds));
        }
        catch (OperationCanceledException)
        {
            summary.MarkCancelled();
        }
        catch (TimeoutException)
        {
            monitor.Trip(RunLimitsMonitor.WallTimeCap);
            summary.MarkCancelled();
        }
        catch (Exception ex) when (ex is not BenchmarkIsolationException)
        {
            if (monitor.CapHit is not null)
            {
                summary.MarkCancelled();
            }
            else
            {
                summary.MarkRunnerError($"{ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private TaskResult BuildResult(
        BenchmarkTask task,
        RunLimitsMonitor monitor,
        ApprovalResponder responder,
        AgentTurnSummary summary,
        VerificationOutcome? verification,
        int turns,
        IReadOnlyList<string> changed,
        long agentMs,
        long totalMs)
    {
        var stopReason = monitor.CapHit is not null ? StopReasons.Cancelled : summary.StopReason;
        var capHit = monitor.CapHit ?? (stopReason == StopReasons.AgentBudget ? "agent_round_ceiling" : null);
        var tokens = new TokenUsage(monitor.PromptTokens, monitor.CompletionTokens, monitor.CacheReadTokens, monitor.CacheCreationTokens);

        var notes = new List<string>();
        if (capHit is not null) notes.Add($"cap hit: {capHit}");
        if (summary.Error is { } error) notes.Add($"model error ({error.Kind}): {error.Detail}");
        if (summary.RunnerError is not null) notes.Add($"agent loop failed: {summary.RunnerError}");
        if (summary.UnknownEventTypes.Count > 0) notes.Add("unrecognised stream events: " + string.Join(", ", summary.UnknownEventTypes));
        var denied = responder.DeniedCommands;
        if (denied.Count > 0)
        {
            notes.Add("approval needed (denied by the benchmark policy): " +
                      string.Join(" | ", denied.Take(MaxListedCommands)) +
                      (denied.Count > MaxListedCommands ? $" (+{denied.Count - MaxListedCommands} more)" : string.Empty));
        }
        if (verification is null)
        {
            notes.Add("hidden verification not run: it executes agent-written code, which was not enabled for this run (--allow-agent-code)");
        }
        else if (!verification.Passed)
        {
            notes.Add(verification.TimedOut ? "verification timed out" : $"verification failed (exit code {verification.ExitCode})");
            if (verification.OutputTail.Length > 0) notes.Add(verification.OutputTail);
        }

        bool passed = verification is { Passed: true };
        return new TaskResult
        {
            Id = task.Id,
            Outcome = passed ? TaskResult.OutcomePassed : TaskResult.OutcomeFailed,
            Success = passed,
            FailureCategory = passed ? null : Categorize(capHit, stopReason, denied.Count, verificationRan: verification is not null),
            StopReason = stopReason,
            CapHit = capHit,
            Turns = turns,
            ModelRoundTrips = monitor.ModelRoundTrips,
            ToolCalls = monitor.ToolCalls,
            ToolCallsByTool = monitor.ToolCallsByTool,
            FailedToolCalls = summary.FailedToolCalls,
            ApprovalsRequested = responder.Requested,
            ApprovalsDenied = denied.Count,
            Tokens = tokens,
            EstimatedCostUsd = UsageCostCalculator.Calculate(
                UsageCostCalculator.ResolvePricing(_settings.Target.Provider, _settings.Target.ModelId),
                ClampToInt(tokens.Prompt),
                ClampToInt(tokens.Completion),
                ClampToInt(tokens.CacheRead),
                ClampToInt(tokens.CacheCreation)),
            DurationMs = totalMs,
            AgentDurationMs = agentMs,
            VerificationDurationMs = verification?.DurationMs ?? 0,
            FilesChanged = changed.Count,
            ChangedFiles = changed.Take(MaxListedFiles).ToList(),
            Notes = notes
        };
    }

    /// <summary>The failure category of a task whose verification did not pass.</summary>
    public static string Categorize(string? capHit, string stopReason, int approvalsDenied, bool verificationRan = true)
    {
        if (capHit is not null) return FailureCategories.CapHit;
        return stopReason switch
        {
            StopReasons.LoopGuard => FailureCategories.LoopGuard,
            StopReasons.ModelError => FailureCategories.ModelError,
            _ when approvalsDenied > 0 || !verificationRan => FailureCategories.ApprovalNeeded,
            StopReasons.Completed => FailureCategories.VerificationFailed,
            _ => FailureCategories.Other
        };
    }

    /// <summary>Adds what every record carries and sanitizes all free text.</summary>
    private TaskResult Finish(BenchmarkTask task, ScriptedScenario? scenario, TaskResult result)
    {
        result = result with
        {
            Scenario = scenario?.Name,
            Title = task.Title,
            Toolchain = task.Toolchain,
            Notes = result.Notes.Select(_settings.Sanitizer.Sanitize).ToList(),
            ChangedFiles = result.ChangedFiles.Select(_settings.Sanitizer.Sanitize).ToList()
        };

        if (scenario is null)
        {
            return result;
        }

        // A skipped task says nothing about the scenario's expectation.
        return result with
        {
            Expected = scenario.Expect,
            ExpectationMet = result.Outcome == TaskResult.OutcomeSkipped ? null : scenario.Expect.Contains(result.OutcomeKey)
        };
    }

    private void KeepWorkspace(BenchmarkTask task, ScriptedScenario? scenario, BenchmarkSandbox sandbox)
    {
        if (string.IsNullOrWhiteSpace(_settings.KeepWorkspacesDirectory))
        {
            return;
        }

        var destination = KeepDestination(_settings.KeepWorkspacesDirectory, task.Id, scenario?.Name);
        SafeDelete.DeleteTree(destination);
        DirectoryCopy.Copy(sandbox.Workspace, destination, WorkspaceSnapshot.IsIgnoredDirectory);
    }

    /// <summary>
    /// The folder a task's workspace is kept in. Ids and scenario names are validated when they are loaded;
    /// they are reduced to safe characters again here, and the result has to lie strictly inside
    /// <paramref name="keepDirectory"/>, because the folder is deleted before it is written.
    /// </summary>
    /// <exception cref="BenchmarkIsolationException">The folder would not be inside the keep directory.</exception>
    public static string KeepDestination(string keepDirectory, string taskId, string? scenarioName)
    {
        var name = scenarioName is null or ScriptedScenario.SolveName ? taskId : $"{taskId}-{scenarioName}";
        var safe = new string(name.Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-' ? c : '_').ToArray());
        if (safe.Length == 0 || safe.Length > 120)
        {
            throw new BenchmarkIsolationException("Refusing to keep a workspace: the task or scenario name is not usable as a folder name.");
        }

        var root = Path.GetFullPath(keepDirectory);
        var destination = Path.GetFullPath(Path.Combine(root, safe));
        if (!IsolationGuard.IsInside(destination, root) ||
            !string.Equals(Path.GetDirectoryName(destination), root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.Ordinal))
        {
            throw new BenchmarkIsolationException("Refusing to keep a workspace outside the output directory.");
        }
        return destination;
    }

    private Dictionary<string, string> Placeholders()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in ToolchainLocator.KnownNames)
        {
            if (_settings.Toolchains.Find(name) is { } toolchain)
            {
                values[name] = toolchain.Command;
            }
        }
        return values;
    }

    private static int ClampToInt(long value) => (int)Math.Clamp(value, 0, int.MaxValue);
}
