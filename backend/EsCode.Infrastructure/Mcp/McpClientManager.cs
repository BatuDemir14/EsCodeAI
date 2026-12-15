using System.Collections.Concurrent;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

using WorkspaceModel = EsCode.Domain.Entities.Workspace;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Owns the runtimes of all MCP servers. User servers (trusted) run while enabled; servers from a workspace root's
/// <c>.mcp.json</c> (untrusted project content) run only while the user's approval matches their current fingerprint,
/// so a changed command stops the server until it is approved again. User servers run in a neutral folder in the
/// app data directory, workspace servers in their root. Everything is stopped, process trees included, when the app
/// shuts down (and killed on process exit).
/// </summary>
internal sealed class McpClientManager : IMcpClientManager, IAsyncDisposable, IDisposable
{
    private readonly McpUserServerStore _userServers;
    private readonly McpWorkspaceApprovalRepository _approvals;
    private readonly IMcpTransportFactory _factory;
    private readonly McpRuntimeOptions _options;
    private readonly IAppDataPaths _paths;
    private readonly McpApprovalGate _gate;
    private readonly IAuditRepository _audit;
    private readonly ConcurrentDictionary<string, McpServerRuntime> _runtimes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task> _syncedWorkspaces = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private int _disposed;

    public McpClientManager(
        McpUserServerStore userServers,
        McpWorkspaceApprovalRepository approvals,
        IMcpTransportFactory factory,
        McpRuntimeOptions options,
        IAppDataPaths paths,
        McpApprovalGate gate,
        IAuditRepository audit)
    {
        _userServers = userServers;
        _approvals = approvals;
        _factory = factory;
        _options = options;
        _paths = paths;
        _gate = gate;
        _audit = audit;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public async Task<IReadOnlyList<McpServerStatus>> GetStatusAsync(WorkspaceModel? workspace, CancellationToken ct = default)
    {
        EnsureStarted(workspace);
        var definitions = await LoadDefinitionsAsync(workspace, ct);
        var exposedNames = GetBindings(workspace).ToDictionary(b => (b.ServerKey, b.ToolName), b => b.ExposedName);
        return definitions.Select(d => BuildStatus(d, exposedNames)).ToList();
    }

    public async Task SyncAsync(WorkspaceModel? workspace, CancellationToken ct = default)
    {
        await _syncLock.WaitAsync(ct);
        try
        {
            if (Volatile.Read(ref _disposed) == 1) return;
            var definitions = await LoadDefinitionsAsync(workspace, ct);
            var starts = new List<Task>();
            foreach (var definition in definitions)
            {
                if (ShouldRun(definition)) starts.Add(EnsureRunningAsync(definition, ct));
                else await RemoveRuntimeAsync(definition.Key);
            }

            var known = definitions.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
            var roots = RootsOf(workspace);
            foreach (var runtime in _runtimes.Values.ToList())
            {
                var definition = runtime.Definition;
                var inScope = !definition.IsWorkspace || roots.Contains(McpServerFingerprint.NormalizeRoot(definition.WorkspaceRoot!));
                if (inScope && !known.Contains(definition.Key)) await RemoveRuntimeAsync(definition.Key);
            }
            await Task.WhenAll(starts);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public void EnsureStarted(WorkspaceModel? workspace)
    {
        if (Volatile.Read(ref _disposed) == 1) return;
        var scope = string.Join("\n", RootsOf(workspace).Order(StringComparer.Ordinal));
        // One sync at a time per scope; a finished one is replaced, so edits of .mcp.json are picked up on the next call.
        _syncedWorkspaces.AddOrUpdate(
            scope,
            _ => Task.Run(() => SyncAsync(workspace)),
            (_, previous) => previous.IsCompleted ? Task.Run(() => SyncAsync(workspace)) : previous);
    }

    public async Task<bool> RestartAsync(string serverKey, WorkspaceModel? workspace, CancellationToken ct = default)
    {
        var definition = (await LoadDefinitionsAsync(workspace, ct)).FirstOrDefault(d => d.Key == serverKey)
                         ?? (_runtimes.TryGetValue(serverKey, out var known) ? known.Definition : null);
        if (definition is null || !ShouldRun(definition)) return false;

        if (await GetOrCreateRuntimeAsync(definition) is not { } runtime) return false;
        await runtime.StartAsync(definition, resetRestarts: true, ct);
        return true;
    }

    public Task StopAsync(string serverKey) => RemoveRuntimeAsync(serverKey);

    public async Task StopWorkspaceServersAsync(string rootPath)
    {
        var root = McpServerFingerprint.NormalizeRoot(rootPath);
        foreach (var runtime in _runtimes.Values.ToList())
        {
            var definition = runtime.Definition;
            if (!definition.IsWorkspace) continue;
            var serverRoot = McpServerFingerprint.NormalizeRoot(definition.WorkspaceRoot!);
            if (serverRoot == root || serverRoot.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                await RemoveRuntimeAsync(definition.Key);
            }
        }
    }

    private async Task RemoveRuntimeAsync(string serverKey)
    {
        _gate.ClearServer(serverKey);
        if (_runtimes.TryRemove(serverKey, out var runtime)) await runtime.DisposeAsync();
    }

    public IReadOnlyList<string> GetLog(string serverKey) =>
        _runtimes.TryGetValue(serverKey, out var runtime) ? runtime.Log.Snapshot() : [];

    public async Task<bool> ApproveWorkspaceServerAsync(WorkspaceModel workspace, string serverKey, string fingerprint, CancellationToken ct = default)
    {
        var definition = ReadWorkspaceDefinitions(workspace).FirstOrDefault(d => d.Key == serverKey);
        if (definition is null || definition.ConfigError is not null || definition.Fingerprint != fingerprint) return false;

        var approval = _approvals.Get(serverKey) ?? new McpWorkspaceApproval { Key = serverKey };
        // Tool settings ("always", read-only) were given for the previous definition; a changed server starts from "ask".
        if (approval.Fingerprint != fingerprint) approval.ToolPolicies = [];
        approval.WorkspaceRoot = definition.WorkspaceRoot!;
        approval.Name = definition.Name;
        approval.Fingerprint = fingerprint;
        approval.ApprovedAtUtc = DateTime.UtcNow;
        _approvals.Save(approval);
        await _audit.LogAsync(new AuditLogEntry
        {
            Category = "McpApproval",
            Action = "approve_workspace_server",
            Allowed = true,
            Details = $"{definition.ConfigPath}: '{definition.Name}' ({definition.Transport}) onaylandı."
        }, ct);

        return await RestartAsync(serverKey, workspace, ct);
    }

    public async Task<bool> SetToolPolicyAsync(string serverKey, string toolName, McpToolPolicy policy, CancellationToken ct = default)
    {
        policy = McpUserServerStore.Normalize(policy);
        _runtimes.TryGetValue(serverKey, out var runtime);
        if (runtime is { Definition.IsWorkspace: true })
        {
            var approval = _approvals.Get(serverKey) ?? new McpWorkspaceApproval
            {
                Key = serverKey,
                WorkspaceRoot = runtime.Definition.WorkspaceRoot!,
                Name = runtime.Definition.Name
            };
            approval.ToolPolicies[toolName] = policy;
            _approvals.Save(approval);
        }
        else if (!await _userServers.SetToolPolicyAsync(serverKey, toolName, policy, ct))
        {
            return false;
        }

        if (runtime is not null)
        {
            var policies = runtime.Definition.ToolPolicies.ToDictionary(p => p.Key, p => p.Value);
            policies[toolName] = policy;
            runtime.UpdatePolicies(runtime.Definition with { ToolPolicies = policies });
        }
        return true;
    }

    public IReadOnlyList<IToolHandler> GetToolHandlers(WorkspaceModel? workspace) =>
        GetBindings(workspace)
            .Select(b => (IToolHandler)new McpToolHandler(b, _gate, this, _audit, _options.MaxOutputChars))
            .ToList();

    /// <summary>
    /// Tools of the ready servers in scope, in a fixed order (user servers by name, then workspace servers by root and
    /// name; tools by name), so the tool list, and with it the provider's prompt cache, only changes when servers change.
    /// </summary>
    internal List<McpToolBinding> GetBindings(WorkspaceModel? workspace)
    {
        var roots = RootsOf(workspace);
        var ready = _runtimes.Values
            .Where(r => r.State == McpServerState.Ready)
            .Where(r => !r.Definition.IsWorkspace || roots.Contains(McpServerFingerprint.NormalizeRoot(r.Definition.WorkspaceRoot!)))
            .OrderBy(r => r.Definition.IsWorkspace ? 1 : 0)
            .ThenBy(r => r.Definition.WorkspaceRoot ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(r => r.Definition.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Definition.Key, StringComparer.Ordinal)
            .ToList();

        var entries = ready
            .SelectMany(r => r.Tools.Where(t => t.Schema is not null).Select(t => (Runtime: r, Tool: t)))
            .ToList();
        var names = McpToolNamer.Assign(entries.Select(e => (e.Runtime.Definition.Name, e.Tool.Name)).ToList());
        return entries
            .Select((e, i) => new McpToolBinding(e.Runtime, e.Tool.Name, names[i], e.Tool.Description, e.Tool.Schema!.Value))
            .ToList();
    }

    /// <summary>The runtime of a server, for tests.</summary>
    internal McpServerRuntime? FindRuntime(string serverKey) => _runtimes.GetValueOrDefault(serverKey);

    private async Task EnsureRunningAsync(McpServerDefinition definition, CancellationToken ct)
    {
        if (_runtimes.TryGetValue(definition.Key, out var existing) && existing.Definition.Fingerprint == definition.Fingerprint)
        {
            existing.UpdatePolicies(definition with { });
            if (existing.State is McpServerState.Ready or McpServerState.Starting or McpServerState.Failed) return;
        }

        if (await GetOrCreateRuntimeAsync(definition) is not { } runtime) return;
        await runtime.StartAsync(definition, resetRestarts: true, ct);
    }

    /// <summary>Null once the manager is disposed: nothing may start after shutdown began (no orphaned servers).</summary>
    private async Task<McpServerRuntime?> GetOrCreateRuntimeAsync(McpServerDefinition definition)
    {
        if (Volatile.Read(ref _disposed) == 1) return null;
        var runtime = _runtimes.GetOrAdd(definition.Key, _ => CreateRuntime(definition));
        if (Volatile.Read(ref _disposed) == 1)
        {
            _runtimes.TryRemove(definition.Key, out _);
            await runtime.DisposeAsync();
            return null;
        }
        if (runtime.Definition.Fingerprint != definition.Fingerprint) _gate.ClearServer(definition.Key);
        return runtime;
    }

    private McpServerRuntime CreateRuntime(McpServerDefinition definition)
    {
        var workingDirectory = definition.IsWorkspace ? definition.WorkspaceRoot! : NeutralDirectory();
        return new McpServerRuntime(definition, _factory, _options, workingDirectory);
    }

    private string NeutralDirectory()
    {
        var dir = Path.Combine(_paths.EnsureDataRoot(), "mcp");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private bool ShouldRun(McpServerDefinition definition)
    {
        if (!definition.IsEnabled || definition.ConfigError is not null) return false;
        return !definition.IsWorkspace || _approvals.Get(definition.Key)?.Fingerprint == definition.Fingerprint;
    }

    private async Task<List<McpServerDefinition>> LoadDefinitionsAsync(WorkspaceModel? workspace, CancellationToken ct)
    {
        var result = await _userServers.LoadDefinitionsAsync(ct);
        result.AddRange(ReadWorkspaceDefinitions(workspace));
        return result;
    }

    private List<McpServerDefinition> ReadWorkspaceDefinitions(WorkspaceModel? workspace)
    {
        var result = new List<McpServerDefinition>();
        foreach (var root in (workspace?.Roots ?? []).Select(r => r.Path).Where(Directory.Exists).Distinct().Order(StringComparer.Ordinal))
        {
            foreach (var definition in McpWorkspaceConfigReader.Read(root, _options.MaxConfigFileBytes))
            {
                // Tool settings only apply to the definition they were given for (the approved fingerprint).
                var approval = _approvals.Get(definition.Key);
                result.Add(approval is not null && approval.Fingerprint == definition.Fingerprint
                    ? definition with { ToolPolicies = approval.ToolPolicies }
                    : definition);
            }
        }
        return result;
    }

    private McpServerStatus BuildStatus(McpServerDefinition definition, Dictionary<(string, string), string> exposedNames)
    {
        _runtimes.TryGetValue(definition.Key, out var runtime);
        var running = runtime is not null && runtime.Definition.Fingerprint == definition.Fingerprint;
        var approvalNeeded = definition.IsWorkspace && definition.ConfigError is null && !ShouldRun(definition);

        var state = definition switch
        {
            { ConfigError: not null } => McpServerState.Failed,
            _ when approvalNeeded => McpServerState.AwaitingApproval,
            _ when running => runtime!.State,
            { IsEnabled: false } => McpServerState.Stopped,
            _ => McpServerState.Starting
        };
        var tools = running
            ? runtime!.Tools.Select(t =>
            {
                var policy = definition.PolicyFor(t.Name);
                return new McpToolInfo(
                    t.Name,
                    exposedNames.GetValueOrDefault((definition.Key, t.Name)),
                    t.Description,
                    policy.Approval,
                    policy.ReadOnly,
                    t.SkippedReason);
            }).ToList()
            : [];

        return new McpServerStatus(
            definition.Key,
            definition.Name,
            definition.Source,
            definition.Transport,
            definition.IsEnabled,
            state,
            definition.ConfigError ?? (running ? runtime!.Error : null),
            tools,
            running ? runtime!.RestartCount : 0,
            definition.WorkspaceRoot,
            approvalNeeded ? ToApprovalRequest(definition) : null);
    }

    private McpApprovalRequest ToApprovalRequest(McpServerDefinition d)
    {
        var (executable, runsProjectFile) = d.Transport == McpServerConfig.TransportStdio
            ? McpCommandResolver.Describe(d.Command, d.WorkspaceRoot!)
            : (string.Empty, false);
        var previous = _approvals.Get(d.Key);
        return new McpApprovalRequest(
            d.Transport,
            d.Command,
            executable,
            runsProjectFile,
            d.Args,
            ShowValues(d.Env),
            d.Url,
            ShowValues(d.Headers),
            d.ConfigPath,
            d.Fingerprint,
            previous is { ToolPolicies.Count: > 0 } && previous.Fingerprint != d.Fingerprint);
    }

    private static List<McpApprovalValue> ShowValues(IReadOnlyDictionary<string, string> values) =>
        values.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new McpApprovalValue(p.Key, p.Value.Length > 200 ? p.Value[..200] + $" … ({p.Value.Length} karakter)" : p.Value))
            .ToList();

    private static HashSet<string> RootsOf(WorkspaceModel? workspace) =>
        (workspace?.Roots ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r.Path) && Path.IsPathFullyQualified(r.Path))
            .Select(r => McpServerFingerprint.NormalizeRoot(r.Path))
            .ToHashSet(StringComparer.Ordinal);

    private void OnProcessExit(object? sender, EventArgs e)
    {
        foreach (var runtime in _runtimes.Values) runtime.KillNow();
    }

    /// <summary>For containers disposed synchronously (tests, the benchmark host): same as <see cref="DisposeAsync"/>.</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        // Let a running sync finish (it starts nothing new once _disposed is set), then stop everything.
        var locked = await _syncLock.WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            var runtimes = _runtimes.Values.ToList();
            _runtimes.Clear();
            await Task.WhenAll(runtimes.Select(r => r.DisposeAsync().AsTask()));
        }
        finally
        {
            if (locked) _syncLock.Release();
        }
    }
}
