using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent;
using EsCode.Tests.Api;
using EsCode.Tests.Checkpoints;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Sessions;

/// <summary>Rename, pin and fork (issue #60) through the real HTTP API, with checkpoints taken by real turns.</summary>
public sealed class ChatSessionsApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly AgentTestHost.ScriptedLlm _llm = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _workspace;

    public ChatSessionsApiTests(EsCodeApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILlmClient>(_llm);
            services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(_llm));
        }));
        _workspace = Path.Combine(Path.GetTempPath(), "EsCodeSessionsApi_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_workspace);
    }

    public void Dispose() => CheckpointTestSupport.DeleteDirectory(_workspace);

    private async Task<List<JsonElement>> StreamTurnAsync(HttpClient client, string sessionId, string prompt, string permissionMode = "ask")
    {
        using var response = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            sessionId,
            userPrompt = prompt,
            modeId = "agent",
            providerId = "local-lmstudio",
            modelId = "mock-model",
            workspacePath = _workspace,
            permissionMode
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync()).Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .Select(line => JsonElement.Parse(line["data: ".Length..]))
            .ToList();
    }

    private static string NewId(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    private async Task<JsonElement> GetSessionAsync(HttpClient client, string id) =>
        JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{id}"));

    [Fact]
    public async Task Rename_IsStored_Validated_AndDoesNotChangeTheUpdatedTime()
    {
        using var client = _factory.CreateClient();
        var id = NewId("rn-");
        _llm.EnqueueText("Merhaba.");
        await StreamTurnAsync(client, id, "selam");
        var before = (await GetSessionAsync(client, id)).GetProperty("updatedAtUtc").GetString();

        using var ok = await client.PutAsJsonAsync($"/api/chat/sessions/{id}/title", new { title = "  Sepet hatası  " });
        using var empty = await client.PutAsJsonAsync($"/api/chat/sessions/{id}/title", new { title = "   " });
        using var tooLong = await client.PutAsJsonAsync($"/api/chat/sessions/{id}/title", new { title = new string('x', 121) });
        using var missing = await client.PutAsJsonAsync("/api/chat/sessions/does-not-exist/title", new { title = "x" });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var after = await GetSessionAsync(client, id);
        Assert.Equal("Sepet hatası", after.GetProperty("title").GetString());
        Assert.Equal(before, after.GetProperty("updatedAtUtc").GetString());
    }

    [Fact]
    public async Task Pin_PutsTheSessionFirstInTheHistory_AndIsReportedInTheList()
    {
        using var client = _factory.CreateClient();
        var older = NewId("pin-old-");
        var newer = NewId("pin-new-");
        _llm.EnqueueText("bir");
        await StreamTurnAsync(client, older, "birinci");
        _llm.EnqueueText("iki");
        await StreamTurnAsync(client, newer, "ikinci");

        using var pin = await client.PutAsJsonAsync($"/api/chat/sessions/{older}/pinned", new { pinned = true });
        using var missing = await client.PutAsJsonAsync("/api/chat/sessions/does-not-exist/pinned", new { pinned = true });

        Assert.Equal(HttpStatusCode.OK, pin.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var list = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions?workspacePath={Uri.EscapeDataString(_workspace)}"))
            .EnumerateArray().ToList();
        var ids = list.Select(s => s.GetProperty("id").GetString()).ToList();
        Assert.True(ids.IndexOf(older) < ids.IndexOf(newer));
        Assert.True(list.Single(s => s.GetProperty("id").GetString() == older).GetProperty("isPinned").GetBoolean());
        Assert.False(list.Single(s => s.GetProperty("id").GetString() == newer).GetProperty("isPinned").GetBoolean());

        using var unpin = await client.PutAsJsonAsync($"/api/chat/sessions/{older}/pinned", new { pinned = false });
        Assert.False((await GetSessionAsync(client, older)).GetProperty("isPinned").GetBoolean());
    }

    [Fact]
    public async Task Fork_CopiesTheChat_KeepsFilesAndCheckpointsWithTheOriginal()
    {
        using var client = _factory.CreateClient();
        var id = NewId("fork-");
        File.WriteAllText(Path.Combine(_workspace, "a.txt"), "v1");
        _llm.EnqueueToolCalls(("edit_file", "{\"path\":\"a.txt\",\"target\":\"v1\",\"replacement\":\"by agent\"}"));
        _llm.EnqueueText("a.txt güncellendi.");
        var first = await StreamTurnAsync(client, id, "a.txt dosyasını değiştir", permissionMode: "accept_edits");
        var checkpointId = first.Single(e => e.GetProperty("type").GetString() == "checkpoint")
            .GetProperty("checkpoint").GetProperty("id").GetString();
        _llm.EnqueueText("Tamam.");
        await StreamTurnAsync(client, id, "ikinci soru", permissionMode: "accept_edits");
        var original = await GetSessionAsync(client, id);
        var messages = original.GetProperty("messages").EnumerateArray().ToList();
        var secondUser = messages.Last(m => m.GetProperty("role").GetString() == "user").GetProperty("id").GetString();

        using var response = await client.PostAsJsonAsync($"/api/chat/sessions/{id}/fork", new { messageId = secondUser });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Forked", result.GetProperty("status").GetString());
        Assert.Equal("ikinci soru", result.GetProperty("prompt").GetString());
        var forkId = result.GetProperty("session").GetProperty("id").GetString()!;
        var fork = await GetSessionAsync(client, forkId);
        Assert.Equal(id, fork.GetProperty("forkedFromSessionId").GetString());
        Assert.Equal("accept_edits", fork.GetProperty("permissionMode").GetString());
        Assert.Equal(
            messages.TakeWhile(m => m.GetProperty("id").GetString() != secondUser).Select(m => m.GetProperty("content").GetString()),
            fork.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()));

        // Files are not rewound by a fork; the original keeps every message and its checkpoint.
        Assert.Equal("by agent", File.ReadAllText(Path.Combine(_workspace, "a.txt")));
        Assert.Equal(messages.Count, (await GetSessionAsync(client, id)).GetProperty("messages").GetArrayLength());
        var originalList = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{id}/checkpoints"));
        Assert.Contains(originalList.GetProperty("checkpoints").EnumerateArray(), c => c.GetProperty("id").GetString() == checkpointId);

        // The fork has no restore points of its own and cannot use the original's.
        var forkList = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{forkId}/checkpoints"));
        Assert.Equal(0, forkList.GetProperty("checkpoints").GetArrayLength());
        using var preview = await client.GetAsync($"/api/chat/sessions/{forkId}/checkpoints/{checkpointId}/preview");
        using var restore = await client.PostAsJsonAsync(
            $"/api/chat/sessions/{forkId}/checkpoints/{checkpointId}/restore", new { mode = "files" });
        Assert.Equal(HttpStatusCode.NotFound, preview.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, restore.StatusCode);
        Assert.Equal("by agent", File.ReadAllText(Path.Combine(_workspace, "a.txt")));
    }

    [Fact]
    public async Task Fork_Errors_AreReportedWithoutCreatingASession()
    {
        using var client = _factory.CreateClient();
        var id = NewId("fork-err-");
        _llm.EnqueueText("Yanıt.");
        await StreamTurnAsync(client, id, "soru");
        var assistant = (await GetSessionAsync(client, id)).GetProperty("messages").EnumerateArray()
            .First(m => m.GetProperty("role").GetString() == "assistant").GetProperty("id").GetString();
        var countBefore = (await _factory.Services.GetRequiredService<IChatRepository>().GetSessionsAsync()).Count;

        using var unknownSession = await client.PostAsJsonAsync("/api/chat/sessions/does-not-exist/fork", new { messageId = "x" });
        using var notUser = await client.PostAsJsonAsync($"/api/chat/sessions/{id}/fork", new { messageId = assistant });
        using var noMessage = await client.PostAsJsonAsync($"/api/chat/sessions/{id}/fork", new { messageId = "" });

        Assert.Equal(HttpStatusCode.NotFound, unknownSession.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notUser.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noMessage.StatusCode);
        Assert.Equal(countBefore, (await _factory.Services.GetRequiredService<IChatRepository>().GetSessionsAsync()).Count);
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
