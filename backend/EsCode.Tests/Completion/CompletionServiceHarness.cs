using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Completion;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Completion;

/// <summary>Real settings and provider resolution over a temp database, with the given model client.</summary>
public sealed class CompletionServiceHarness : IDisposable
{
    private readonly AgentTestHost _host;

    public CompletionServiceHarness(ILlmClient client, TimeSpan? timeout = null)
    {
        _host = new AgentTestHost(llmClient: client);
        Clock = new ManualTimeProvider();
        Backoff = new InlineCompletionBackoff(Clock);
        Service = new InlineCompletionService(
            _host.Get<ISettingsService>(),
            _host.Get<IProviderModelResolver>(),
            new FixedLlmClientFactory(client),
            Backoff,
            Usage,
            new InlineCompletionOptions { Timeout = timeout ?? TimeSpan.FromSeconds(3) },
            Logger);
    }

    public InlineCompletionService Service { get; }
    public ManualTimeProvider Clock { get; }
    public InlineCompletionBackoff Backoff { get; }
    public InlineCompletionUsageTracker Usage { get; } = new();
    public ListLogger<InlineCompletionService> Logger { get; } = new();
    public ISettingsService Settings => _host.Get<ISettingsService>();

    public async Task EnableAsync(string? providerId = null, string? modelId = null)
    {
        var settings = await Settings.GetSettingsAsync();
        settings.InlineCompletionEnabled = true;
        settings.InlineCompletionProviderId = providerId;
        settings.InlineCompletionModelId = modelId;
        await Settings.SaveSettingsAsync(settings);
    }

    public static InlineCompletionRequest Request(string path = "src/add.ts", string prefix = "function add(a, b) {\n", string suffix = "\n}") =>
        new(path, "typescript", prefix, suffix);

    public void Dispose() => _host.Dispose();
}
