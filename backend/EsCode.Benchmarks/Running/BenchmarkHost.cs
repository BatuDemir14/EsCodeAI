using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Benchmarks.Definitions;
using EsCode.Infrastructure;
using EsCode.Infrastructure.Llm;
using EsCode.Infrastructure.Terminal;
using EsCode.Infrastructure.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// The services of one task run: the same composition as the API (<c>AddEsCodeCore</c>), in process, over the
/// run's own data directory. Nothing is hosted and no port is opened. Five registrations differ from the
/// application, all of them additions made here:
/// the model client is metered, the provider comes from memory instead of the database, the
/// <c>web_fetch</c> and <c>web_search</c> tools are left out so a task is not solved by fetching an answer with it, and commands are
/// started by the <see cref="BenchmarkTerminalService"/> (argument arrays, scrubbed environment), and user-defined hooks are off.
/// </summary>
public sealed class BenchmarkHost : IDisposable
{
    private readonly ServiceProvider _provider;

    private BenchmarkHost(ServiceProvider provider) => _provider = provider;

    /// <param name="modelClient">The model client to use; null uses the application's real provider clients.</param>
    /// <exception cref="BenchmarkIsolationException">The services did not resolve to the run's own directories.</exception>
    public static BenchmarkHost Create(
        string runRoot,
        BenchmarkSandbox sandbox,
        ModelTarget target,
        RunLimitsMonitor monitor,
        ILlmClient? modelClient,
        BenchmarkApprovalPolicy policy)
    {
        var services = new ServiceCollection();
        services.AddEsCodeCore(sandbox.DatabasePath);
        // No language servers: runs stay deterministic and never start tsserver or csharp-ls in a task folder.
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);

        foreach (var webTool in services
                     .Where(d => d.ImplementationType == typeof(WebFetchTool) || d.ImplementationType == typeof(WebSearchTool))
                     .ToList())
        {
            services.Remove(webTool);
        }

        services.AddSingleton<ITerminalService>(sp => new BenchmarkTerminalService(
            new ProcessTerminalService(sp.GetRequiredService<IWorkspaceService>()), policy, sandbox));
        services.AddSingleton<IProviderModelResolver>(new FixedProviderResolver(target));
        // Hooks never run in a benchmark: neither the user's nor a task workspace's.
        services.AddSingleton(HookOptions.Disabled);
        services.AddSingleton<ILlmClientFactory>(sp =>
        {
            if (modelClient is not null)
            {
                return new MeteredLlmClientFactory(_ => modelClient, monitor);
            }

            var real = new LlmClientFactory(sp.GetServices<ILlmClient>());
            return new MeteredLlmClientFactory(real.CreateClient, monitor);
        });

        var provider = services.BuildServiceProvider();
        try
        {
            // Checked before anything touches a database: resolving IAppDataPaths creates nothing.
            IsolationGuard.EnsureIsolated(runRoot, sandbox, provider.GetRequiredService<IAppDataPaths>());
        }
        catch
        {
            provider.Dispose();
            throw;
        }

        return new BenchmarkHost(provider);
    }

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    /// <summary>
    /// Settings of a benchmark run. The terminal approval policy stays "ask" with an empty user allowlist, so
    /// the application's command-safety analysis decides what needs approval and the
    /// <see cref="BenchmarkApprovalPolicy"/> answers; nothing is approved wholesale.
    /// </summary>
    public async Task ConfigureAsync(BenchmarkSandbox sandbox, ModelTarget target, BenchmarkLimits limits, CancellationToken ct = default)
    {
        var settingsService = Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync(ct);
        settings.ActiveWorkspacePath = sandbox.Workspace;
        settings.DefaultProviderId = target.Provider.Id;
        settings.DefaultModelId = target.ModelId;
        settings.AllowAgentFileWrite = true;
        settings.AllowAgentTerminal = true;
        settings.TerminalApprovalPolicy = "ask";
        settings.RequireApprovalForMutatingCommands = true;
        settings.CommandAllowlist = new List<string>();
        settings.ApplyChangesImmediatelyWithCheckpoint = true;
        settings.AgentTimeoutSeconds = Math.Clamp(limits.WallTimeSeconds, 10, 120);
        await settingsService.SaveSettingsAsync(settings, ct);
    }

    public void Dispose() => _provider.Dispose();
}
