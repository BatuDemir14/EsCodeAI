using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Tests.Workspaces;

namespace EsCode.Tests.Api;

/// <summary>The background-job endpoints over HTTP (issue #18), against temp folders that are not repositories.</summary>
public sealed class BackgroundJobsApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly TwoRootWorkspace _folders = new();

    public BackgroundJobsApiTests(EsCodeApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _folders.Dispose();
    }

    private async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body);
    }

    [Fact]
    public async Task AFolderThatIsNotARepository_IsRefusedWithItsReason()
    {
        var workspace = await JsonAsync(await _client.PostAsJsonAsync("/api/workspaces", new { paths = new[] { _folders.ApiPath } }), HttpStatusCode.OK);
        var workspaceId = workspace.GetProperty("id").GetString()!;

        var check = await JsonAsync(await _client.GetAsync($"/api/agents/jobs/root-check?workspaceId={workspaceId}"), HttpStatusCode.OK);
        var start = await JsonAsync(
            await _client.PostAsJsonAsync("/api/agents/jobs", new { prompt = "iş", workspaceId, isolation = "worktree" }),
            HttpStatusCode.BadRequest);

        Assert.False(check.GetProperty("available").GetBoolean());
        Assert.Contains("Git deposu değil", check.GetProperty("reason").GetString());
        Assert.Contains("Git deposu değil", start.GetProperty("error").GetString());
    }

    [Fact]
    public async Task UnknownJobs_Are404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/agents/jobs/yok")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/agents/jobs/yok/changes")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync("/api/agents/jobs/yok/merge", new { squash = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/agents/jobs/yok/discard", null)).StatusCode);
    }

    [Fact]
    public void AChatRequestBody_CannotCarryBackgroundJobOptions()
    {
        var request = JsonSerializer.Deserialize<ChatTurnRequest>(
            """{"sessionId":"s","userPrompt":"p","modeId":"agent","background":{"jobId":"x","tokenBudget":1}}""",
            WebJson);

        Assert.Null(request!.Background);
    }
}
