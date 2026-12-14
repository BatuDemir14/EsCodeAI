using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent;
using EsCode.Tests.Checkpoints;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Api;

/// <summary>Checkpoints through the real HTTP API: a streamed turn, then list, preview and restore.</summary>
public sealed class CheckpointsApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _baseFactory;
    private readonly AgentTestHost.ScriptedLlm _llm = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _workspace;

    public CheckpointsApiTests(EsCodeApiFactory factory)
    {
        _baseFactory = factory;
        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILlmClient>(_llm);
            services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(_llm));
        }));
        _workspace = Path.Combine(Path.GetTempPath(), "EsCodeCheckpointApi_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_workspace);
    }

    public void Dispose() => CheckpointTestSupport.DeleteDirectory(_workspace);

    private async Task<List<JsonElement>> StreamTurnAsync(HttpClient client, string sessionId, string prompt)
    {
        using var response = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            sessionId,
            userPrompt = prompt,
            modeId = "agent",
            providerId = "local-lmstudio",
            modelId = "mock-model",
            workspacePath = _workspace
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync()).Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .Select(line => JsonElement.Parse(line["data: ".Length..]))
            .ToList();
    }

    private async Task<(string SessionId, string CheckpointId)> RunEditingTurnAsync(HttpClient client)
    {
        var sessionId = "cp-" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(Path.Combine(_workspace, "a.txt"), "v1");
        _llm.EnqueueToolCalls(
            ("edit_file", "{\"path\":\"a.txt\",\"target\":\"v1\",\"replacement\":\"by agent\"}"),
            ("write_file", "{\"path\":\"created.txt\",\"content\":\"by agent\"}"));
        _llm.EnqueueText("Changed a.txt and created created.txt as you asked me to.");

        var events = await StreamTurnAsync(client, sessionId, "edit the files");
        Assert.Equal("done", events[^1].GetProperty("type").GetString());
        var checkpoint = events.Single(e => e.GetProperty("type").GetString() == "checkpoint");
        return (sessionId, checkpoint.GetProperty("checkpoint").GetProperty("id").GetString()!);
    }

    [Fact]
    public async Task Turn_List_Preview_RestoreFilesAndChat_OverHttp()
    {
        using var client = _factory.CreateClient();
        var (sessionId, checkpointId) = await RunEditingTurnAsync(client);
        Assert.Equal("by agent", File.ReadAllText(Path.Combine(_workspace, "a.txt")));

        var list = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{sessionId}/checkpoints"));
        Assert.True(list.GetProperty("available").GetBoolean());
        var listed = list.GetProperty("checkpoints").EnumerateArray().Single();
        Assert.Equal(checkpointId, listed.GetProperty("id").GetString());
        Assert.Equal("turn", listed.GetProperty("kind").GetString());
        var session = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{sessionId}"));
        Assert.Equal(
            session.GetProperty("messages")[0].GetProperty("id").GetString(),
            listed.GetProperty("messageId").GetString());

        var preview = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{sessionId}/checkpoints/{checkpointId}/preview"));
        var files = preview.GetProperty("roots")[0].GetProperty("files").EnumerateArray()
            .Select(f => $"{f.GetProperty("path").GetString()}:{f.GetProperty("change").GetString()}").ToList();
        Assert.Equal(["a.txt:modify", "created.txt:delete"], files);
        Assert.Equal(2, preview.GetProperty("messagesToDelete").GetInt32());
        Assert.Equal(2, preview.GetProperty("pendingDiffsToCancel").GetInt32());

        using var response = await client.PostAsJsonAsync(
            $"/api/chat/sessions/{sessionId}/checkpoints/{checkpointId}/restore", new { mode = "filesAndChat" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Ok", result.GetProperty("status").GetString());
        Assert.Equal("edit the files", result.GetProperty("restoredPrompt").GetString());
        Assert.Equal(2, result.GetProperty("deletedMessageIds").GetArrayLength());
        Assert.False(string.IsNullOrEmpty(result.GetProperty("undoCheckpointId").GetString()));
        Assert.Equal("v1", File.ReadAllText(Path.Combine(_workspace, "a.txt")));
        Assert.False(File.Exists(Path.Combine(_workspace, "created.txt")));
        var after = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{sessionId}"));
        Assert.Equal(0, after.GetProperty("messages").GetArrayLength());
        var pending = JsonElement.Parse(await client.GetStringAsync(
            $"/api/diffs?workspacePath={Uri.EscapeDataString(_workspace)}&status={(int)DiffReviewStatus.Pending}"));
        Assert.Equal(0, pending.GetArrayLength());

        // Snapshots of this host live in its own temp folder.
        Assert.True(Directory.Exists(_baseFactory.CheckpointDirectory));
    }

    [Fact]
    public async Task CheckpointThroughAnotherSessionsUrl_Is404_AndUnknownIdsAre404()
    {
        using var client = _factory.CreateClient();
        var (sessionId, checkpointId) = await RunEditingTurnAsync(client);
        var other = "other-" + Guid.NewGuid().ToString("N")[..8];
        using (await client.PostAsJsonAsync("/api/chat/sessions", new { id = other, workspacePath = _workspace })) { }

        using var foreignRestore = await client.PostAsJsonAsync($"/api/chat/sessions/{other}/checkpoints/{checkpointId}/restore", new { mode = "files" });
        using var foreignPreview = await client.GetAsync($"/api/chat/sessions/{other}/checkpoints/{checkpointId}/preview");
        using var unknownSession = await client.GetAsync("/api/chat/sessions/does-not-exist/checkpoints");
        using var unknownCheckpoint = await client.PostAsJsonAsync($"/api/chat/sessions/{sessionId}/checkpoints/{Guid.NewGuid():N}/restore", new { mode = "files" });
        using var badMode = await client.PostAsJsonAsync($"/api/chat/sessions/{sessionId}/checkpoints/{checkpointId}/restore", new { mode = "everything" });

        Assert.Equal(HttpStatusCode.NotFound, foreignRestore.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignPreview.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownSession.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownCheckpoint.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badMode.StatusCode);
        Assert.Equal("by agent", File.ReadAllText(Path.Combine(_workspace, "a.txt")));
    }

    [Fact]
    public async Task Restore_Is409_WhileATurnRunsOnTheSession()
    {
        using var client = _factory.CreateClient();
        var (sessionId, checkpointId) = await RunEditingTurnAsync(client);

        using (_factory.Services.GetRequiredService<ISessionTurnTracker>().TryBeginTurn(sessionId, [_workspace]))
        {
            using var response = await client.PostAsJsonAsync($"/api/chat/sessions/{sessionId}/checkpoints/{checkpointId}/restore", new { mode = "files" });
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("Busy", JsonElement.Parse(await response.Content.ReadAsStringAsync()).GetProperty("status").GetString());
        }
        Assert.Equal("by agent", File.ReadAllText(Path.Combine(_workspace, "a.txt")));
    }

    [Fact]
    public async Task CheckpointRoutes_NeedTheSessionToken_AndDeletingTheSessionRemovesItsCheckpoints()
    {
        using var client = _factory.CreateClient();
        var (sessionId, checkpointId) = await RunEditingTurnAsync(client);

        using var anonymous = _factory.CreateClient();
        anonymous.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = await anonymous.PostAsJsonAsync($"/api/chat/sessions/{sessionId}/checkpoints/{checkpointId}/restore", new { mode = "files" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal("by agent", File.ReadAllText(Path.Combine(_workspace, "a.txt")));

        using var deleted = await client.DeleteAsync($"/api/chat/sessions/{sessionId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var store = _factory.Services.GetRequiredService<EsCode.Infrastructure.Checkpoints.CheckpointRepository>();
        Assert.Empty(store.ListForSession(sessionId));
        Assert.Null(store.Get(checkpointId));
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
