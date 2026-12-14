using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Domain.Enums;
using EsCode.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static EsCode.Tests.Agent.AgentTestHost;

namespace EsCode.Tests.Observability;

/// <summary>Recording must never change a turn: a trace store that fails leaves the event stream as it was.</summary>
public sealed class TurnTraceStoreFailureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "EsCodeTraceFail_" + Guid.NewGuid().ToString("N")[..10]);

    [Fact]
    public async Task FailingStore_DoesNotChangeTheTurn()
    {
        var normal = await RunAsync("normal", failingStore: false);
        var failing = await RunAsync("failing", failingStore: true);

        Assert.Equal(normal, failing);
        Assert.EndsWith("done", normal);
    }

    private async Task<string> RunAsync(string name, bool failingStore)
    {
        var workspace = Path.Combine(_dir, name);
        Directory.CreateDirectory(workspace);
        File.WriteAllText(Path.Combine(workspace, "notes.txt"), "first note");
        var llm = new ScriptedLlm();
        llm.EnqueueToolCalls(("read_file", "{\"path\":\"notes.txt\"}"));
        llm.EnqueueText("The file holds one note and nothing else worth mentioning.");

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_dir, name + ".db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        services.AddSingleton<ILlmClient>(llm);
        services.AddSingleton<ILlmClientFactory>(new Factory(llm));
        if (failingStore)
        {
            services.RemoveAll<ITurnTraceRepository>();
            services.AddSingleton<ITurnTraceRepository, ThrowingRepository>();
        }
        using var sp = services.BuildServiceProvider();

        var events = await CollectAsync(sp.GetRequiredService<IAgentOrchestrator>().RunChatTurnAsync(
            new ChatTurnRequest("sess-" + name, "Read notes.txt", "ask", "local-lmstudio", "mock-model", workspace)));
        await sp.GetRequiredService<ITurnTraceSink>().FlushAsync();
        return Types(events);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class Factory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }

    private sealed class ThrowingRepository : ITurnTraceRepository
    {
        private static InvalidOperationException Fail() => new("disk full");
        public Task SaveAsync(TurnTraceRecord trace, IReadOnlyList<TraceRequestText> requestTexts, CancellationToken ct = default) => throw Fail();
        public Task<TurnTraceRecord?> GetByMessageAsync(string messageId, CancellationToken ct = default) => throw Fail();
        public Task<List<TurnTraceRecord>> GetBySessionAsync(string sessionId, CancellationToken ct = default) => throw Fail();
        public Task<List<TraceRequestText>> GetRequestTextsAsync(string traceId, CancellationToken ct = default) => throw Fail();
        public Task DeleteForSessionAsync(string sessionId, CancellationToken ct = default) => throw Fail();
        public Task<int> PruneAsync(int retentionDays, long maxBytes, DateTime nowUtc, CancellationToken ct = default) => throw Fail();
        public Task<long> GetStoredBytesAsync(CancellationToken ct = default) => throw Fail();
    }
}
