using System.Net;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Enums;
using EsCode.Tests.Agent;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Api;

/// <summary><c>POST /api/chat/sessions/{id}/compact</c> through the real HTTP API with a scripted model.</summary>
public sealed class ChatCompactApiTests : IClassFixture<EsCodeApiFactory>
{
    private readonly SummaryAwareLlm _llm = new();
    private readonly WebApplicationFactory<Program> _factory;

    public ChatCompactApiTests(EsCodeApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILlmClient>(_llm);
            services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(_llm));
        }));
    }

    [Fact]
    public async Task Compact_StoresSummary_AndMarksOlderMessagesAsCompacted_InTheDatabase()
    {
        var sessionId = "compact-" + Guid.NewGuid().ToString("N")[..8];
        using var client = _factory.CreateClient();
        var seeded = await CompactionTestSupport.SeedSessionAsync(
            _factory.Services.GetRequiredService<IChatRepository>(), sessionId, 20, 1200,
            customize: (i, m) => { if (i == 1) m.CreatedDiffs.Add(AgentTestHost.Diff("src/api/Orders.cs")); });

        using var response = await client.PostAsync($"/api/chat/sessions/{sessionId}/compact", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Compacted", result.GetProperty("status").GetString());
        Assert.Equal(14, result.GetProperty("compactedMessageIds").GetArrayLength());
        Assert.Equal("summary", result.GetProperty("summary").GetProperty("role").GetString());
        Assert.Equal(14, result.GetProperty("summary").GetProperty("compactedMessageCount").GetInt32());
        Assert.Equal("src/api/Orders.cs", result.GetProperty("summary").GetProperty("compactedFiles")[0].GetString());
        Assert.Single(_llm.SummaryRequests);

        // What the chat panel loads afterwards: every original message is still there, the first 14 flagged.
        var session = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{sessionId}"));
        var messages = session.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(21, messages.Count);
        Assert.All(messages.Take(14), m => Assert.True(m.GetProperty("isCompacted").GetBoolean()));
        Assert.Equal(seeded.Take(14).Select(m => m.Content), messages.Take(14).Select(m => m.GetProperty("content").GetString()));
        Assert.Equal("summary", messages[14].GetProperty("role").GetString());
        Assert.False(messages[14].GetProperty("isCompacted").GetBoolean());
        Assert.All(messages.Skip(15), m => Assert.False(m.GetProperty("isCompacted").GetBoolean()));
        Assert.Equal(seeded.Skip(14).Select(m => m.Id), messages.Skip(15).Select(m => m.GetProperty("id").GetString()));

        // And straight from the database.
        var stored = (await _factory.Services.GetRequiredService<IChatRepository>().GetSessionAsync(sessionId))!.Messages;
        Assert.Equal(14, stored.Count(m => m.IsCompacted));
    }

    [Fact]
    public async Task Compact_UnknownSession_Is404_AndShortSession_ReportsNothingToCompact()
    {
        var sessionId = "short-" + Guid.NewGuid().ToString("N")[..8];
        using var client = _factory.CreateClient();
        await CompactionTestSupport.SeedSessionAsync(_factory.Services.GetRequiredService<IChatRepository>(), sessionId, 4, 200);

        using var missing = await client.PostAsync("/api/chat/sessions/does-not-exist/compact", null);
        using var tooShort = await client.PostAsync($"/api/chat/sessions/{sessionId}/compact", null);

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, tooShort.StatusCode);
        var result = JsonElement.Parse(await tooShort.Content.ReadAsStringAsync());
        Assert.Equal("NothingToCompact", result.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("message").GetString()));
        Assert.Empty(_llm.SummaryRequests);
    }

    [Fact]
    public async Task Compact_WhenTheModelCallFails_Returns200WithFailedStatus_AndTheSessionIsUnchanged()
    {
        var sessionId = "fail-" + Guid.NewGuid().ToString("N")[..8];
        using var client = _factory.CreateClient();
        await CompactionTestSupport.SeedSessionAsync(_factory.Services.GetRequiredService<IChatRepository>(), sessionId, 20, 600);
        _llm.SummaryFailure = new HttpRequestException("provider unavailable");

        using var response = await client.PostAsync($"/api/chat/sessions/{sessionId}/compact", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("Failed", JsonElement.Parse(body).GetProperty("status").GetString());
        Assert.DoesNotContain("provider unavailable", body); // raw provider text stays in the audit log
        var session = JsonElement.Parse(await client.GetStringAsync($"/api/chat/sessions/{sessionId}"));
        Assert.Equal(20, session.GetProperty("messages").GetArrayLength());
    }

    [Fact]
    public async Task Compact_WithoutTheSessionToken_IsRejected()
    {
        using var anonymous = _factory.CreateClient();
        anonymous.DefaultRequestHeaders.Authorization = null;

        using var response = await anonymous.PostAsync("/api/chat/sessions/any/compact", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
