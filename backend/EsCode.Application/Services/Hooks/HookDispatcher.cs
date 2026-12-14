using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Models;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Runs the hooks of one event, user hooks first, then the approved hooks of the project. Each run gets the event
/// as JSON on stdin and <c>ESCODE_FILE_PATH</c>, <c>ESCODE_TOOL_NAME</c>, <c>ESCODE_WORKSPACE</c> in its
/// environment. Exit code 0 continues, 2 blocks (the first block ends the event), any other code is a warning and
/// the turn goes on (issue #16). A PreToolUse hook that cannot give an answer (not started, denied by the command
/// denylist, timed out) fails closed: the call is blocked and the reason is shown. Project hooks never run without
/// approval or in a mode that cannot write files.
/// </summary>
public sealed class HookDispatcher : IHookDispatcher
{
    /// <summary>Separate hook runs per written file of one call (batch_write_files), at most this many.</summary>
    public const int MaxFilesPerCall = 20;

    private readonly IHookCatalogService _catalog;
    private readonly IHookProcessRunner _runner;
    private readonly ITerminalService _terminal;
    private readonly IAppDataPaths _paths;
    private readonly HookOptions _options;
    private readonly ConcurrentDictionary<string, HookRunInfo> _lastRuns = new(StringComparer.Ordinal);

    public HookDispatcher(
        IHookCatalogService catalog,
        IHookProcessRunner runner,
        ITerminalService terminal,
        IAppDataPaths paths,
        HookOptions options)
    {
        _catalog = catalog;
        _runner = runner;
        _terminal = terminal;
        _paths = paths;
        _options = options;
    }

    public IReadOnlyDictionary<string, HookRunInfo> LastRuns => _lastRuns;

    /// <summary>The hooks that would run for <paramref name="invocation"/>, in order (no process is started).</summary>
    public IReadOnlyList<HookDefinition> SelectHooks(HookInvocation invocation)
    {
        if (!_options.Enabled) return [];
        var catalog = _catalog.Load(invocation.Workspace.Roots.Select(r => r.Path).ToList());
        return catalog.Files
            .Where(f => f.Source == HookSources.User || (f.Approved && !invocation.IsReadOnlyMode))
            .OrderBy(f => f.Source == HookSources.User ? 0 : 1)
            .SelectMany(f => f.Hooks)
            .Where(h => h.Event == invocation.Event && catalog.IsEnabled(h))
            .Where(h => !HookEvents.IsToolEvent(h.Event) || HookMatcher.Matches(h.Matcher, invocation.ToolName))
            .ToList();
    }

    public async Task<HookDispatchResult> RunAsync(HookInvocation invocation, CancellationToken ct = default)
    {
        var hooks = SelectHooks(invocation);
        if (hooks.Count == 0) return HookDispatchResult.None;

        var runs = new List<HookRunInfo>();
        var feedback = new List<string>();
        IReadOnlyList<string?> files = invocation.FilePaths is { Count: > 0 } paths
            ? paths.Take(MaxFilesPerCall).Cast<string?>().ToList()
            : [null];

        foreach (var hook in hooks)
        {
            foreach (var file in files)
            {
                var (run, output) = await RunOneAsync(hook, invocation, file, ct);
                runs.Add(run);
                _lastRuns[hook.Key] = run;

                if (run.Outcome == HookOutcomes.Blocked && invocation.Event != HookEvents.PostToolUse)
                {
                    return new HookDispatchResult(true, output, null, runs);
                }
                if (invocation.Event == HookEvents.PreToolUse && run.Outcome is HookOutcomes.Timeout or HookOutcomes.Error)
                {
                    return new HookDispatchResult(true, run.Message, null, runs); // fail closed
                }
                if (invocation.Event == HookEvents.PostToolUse && run.Outcome is HookOutcomes.Ok or HookOutcomes.Blocked &&
                    !string.IsNullOrWhiteSpace(output))
                {
                    feedback.Add(output);
                }
            }
        }

        return new HookDispatchResult(false, null, feedback.Count == 0 ? null : string.Join("\n---\n", feedback), runs);
    }

    private async Task<(HookRunInfo Run, string? Output)> RunOneAsync(
        HookDefinition hook, HookInvocation invocation, string? filePath, CancellationToken ct)
    {
        HookRunInfo Info(string outcome, int? exitCode, long ms, string? message) => new(
            hook.Event, hook.Source, hook.DisplayCommand, hook.Key, invocation.ToolName, outcome, exitCode, ms,
            message is null ? null : HookText.Clean(message, HookText.MaxPreviewChars), DateTime.UtcNow);

        var firstRoot = invocation.Workspace.Roots.FirstOrDefault()?.Path;
        var root = hook.RootPath ?? (firstRoot is null ? null : WorkspacePathGuard.ResolveRealPath(firstRoot) ?? firstRoot);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ESCODE_FILE_PATH"] = filePath ?? string.Empty,
            ["ESCODE_TOOL_NAME"] = invocation.ToolName ?? string.Empty,
            ["ESCODE_WORKSPACE"] = root ?? string.Empty,
            ["ESCODE_HOOK_EVENT"] = hook.Event
        };

        var workingDirectory = ResolveWorkingDirectory(hook, root);
        if (workingDirectory is null)
        {
            return (Info(HookOutcomes.Error, null, 0, "Çalışma klasörü (cwd) çalışma alanının içinde bulunamadı; hook çalıştırılmadı."), null);
        }

        string program;
        List<string> arguments;
        if (hook.Shell)
        {
            program = string.Empty;
            arguments = [];
        }
        else if (hook.Args is not null)
        {
            program = hook.Command;
            arguments = hook.Args.Select(a => HookCommandLine.Substitute(a, values)).ToList();
        }
        else
        {
            HookCommandLine.TrySplit(hook.Command, out var words);
            program = words[0];
            arguments = words.Skip(1).Select(w => HookCommandLine.Substitute(w, values)).ToList();
        }

        // A relative program path ("./tools/check") means the hook's working folder, not the application's.
        if (!hook.Shell && !Path.IsPathRooted(program) && program.IndexOfAny(['/', '\\']) >= 0)
        {
            program = Path.GetFullPath(Path.Combine(workingDirectory, program));
        }

        if (_terminal.IsDeniedCommand(hook.DisplayCommand, invocation.Settings) ||
            _terminal.IsDeniedCommand(string.Join(' ', new[] { program }.Concat(arguments)), invocation.Settings))
        {
            return (Info(HookOutcomes.Error, null, 0, "Komut yasaklı komut listesinde (CommandDenylist); hook çalıştırılmadı."), null);
        }

        var spec = new HookProcessSpec(
            program,
            arguments,
            hook.Shell ? hook.Command : null,
            workingDirectory,
            HookEnvironment.Build(hook, Environment.GetEnvironmentVariables(), values),
            BuildInput(invocation, root, filePath),
            TimeSpan.FromSeconds(hook.TimeoutSeconds));

        var result = await _runner.RunAsync(spec, ct);
        if (result.StartError is not null)
        {
            return (Info(HookOutcomes.Error, null, result.DurationMs, $"Hook başlatılamadı: {result.StartError}"), null);
        }
        if (result.TimedOut)
        {
            return (Info(HookOutcomes.Timeout, null, result.DurationMs, $"Hook {hook.TimeoutSeconds} sn içinde bitmedi; süreç ağacı sonlandırıldı."), null);
        }

        var stderr = result.StandardError.Trim();
        var stdout = result.StandardOutput.Trim();
        return result.ExitCode switch
        {
            0 => (Info(HookOutcomes.Ok, 0, result.DurationMs, stdout.Length > 0 ? stdout : null), stdout),
            2 => (Info(HookOutcomes.Blocked, 2, result.DurationMs, stderr.Length > 0 ? stderr : stdout), stderr.Length > 0 ? stderr : stdout),
            var code => (Info(HookOutcomes.Warning, code, result.DurationMs, stderr.Length > 0 ? stderr : stdout), null)
        };
    }

    private string? ResolveWorkingDirectory(HookDefinition hook, string? root)
    {
        if (root is null)
        {
            // No folder open: a user hook runs in the data directory; a project hook cannot exist without a root.
            return hook.Source == HookSources.User ? _paths.EnsureDataRoot() : null;
        }
        var realRoot = WorkspacePathGuard.ResolveRealPath(root);
        if (realRoot is null) return null;
        if (hook.Cwd is null) return realRoot;
        var realCwd = WorkspacePathGuard.ResolveRealPath(Path.Combine(realRoot, hook.Cwd));
        return realCwd is not null && WorkspacePathGuard.IsInside(realRoot, realCwd) && Directory.Exists(realCwd)
            ? realCwd
            : null;
    }

    private static string BuildInput(HookInvocation invocation, string? root, string? filePath)
    {
        JsonNode? toolInput = null;
        if (!string.IsNullOrWhiteSpace(invocation.ToolInputJson))
        {
            try { toolInput = JsonNode.Parse(invocation.ToolInputJson); }
            catch (JsonException) { toolInput = JsonValue.Create(invocation.ToolInputJson); }
        }

        var input = new JsonObject
        {
            ["event"] = invocation.Event,
            ["toolName"] = invocation.ToolName,
            ["toolInput"] = toolInput,
            ["toolResult"] = invocation.ToolResult is null ? null : HookText.Clean(invocation.ToolResult, 64_000),
            ["workspacePath"] = root,
            ["sessionId"] = invocation.SessionId,
            ["filePath"] = filePath,
            ["prompt"] = invocation.Prompt,
            ["expandedPrompt"] = invocation.ExpandedPrompt
        };
        return input.ToJsonString();
    }
}
