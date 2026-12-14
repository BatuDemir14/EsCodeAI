using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace EsCode.Tests.Api;

/// <summary>
/// <c>/api/hooks</c>: listing user and project hooks with their exact definition, approving a project file only
/// with the fingerprint that was shown, withdrawing approval, and turning a hook off. Bearer-protected.
/// </summary>
public sealed class HooksEndpointTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"escode-hooks-api-{Guid.NewGuid():N}");

    public HooksEndpointTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode"));
    }

    private void WorkspaceHooks(string json) => File.WriteAllText(Path.Combine(_workspace, ".escode", "hooks.json"), json);

    private async Task<JsonElement> ListAsync(HttpClient client)
    {
        var response = await client.GetAsync($"/api/hooks?workspacePath={Uri.EscapeDataString(_workspace)}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement WorkspaceFile(JsonElement body) =>
        body.GetProperty("files").EnumerateArray().Single(f => f.GetProperty("source").GetString() == "workspace");

    [Fact]
    public async Task List_ShowsTheExactDefinition_AndApprovalNeedsTheShownFingerprint()
    {
        WorkspaceHooks("""
            { "hooks": { "PreToolUse": [ { "matcher": "write_file", "command": "node", "args": ["guard.js", "--strict"], "cwd": ".", "env": { "LINT_LEVEL": "warn" }, "timeoutSeconds": 5 } ],
                         "Stop": [ { "command": "bash -c evil" } ] } }
            """);
        using var client = _factory.CreateClient();

        var file = WorkspaceFile(await ListAsync(client));
        Assert.False(file.GetProperty("approved").GetBoolean());
        var hook = Assert.Single(file.GetProperty("hooks").EnumerateArray());
        Assert.Equal("PreToolUse", hook.GetProperty("event").GetString());
        Assert.Equal("write_file", hook.GetProperty("matcher").GetString());
        Assert.Equal("node", hook.GetProperty("command").GetString());
        Assert.Equal(["guard.js", "--strict"], hook.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("warn", hook.GetProperty("env").GetProperty("LINT_LEVEL").GetString());
        Assert.Equal(5, hook.GetProperty("timeoutSeconds").GetInt32());
        Assert.True(hook.GetProperty("enabled").GetBoolean());
        var body = await ListAsync(client);
        Assert.Contains(body.GetProperty("problems").EnumerateArray(), p => p.GetProperty("message").GetString()!.Contains("kabuk", StringComparison.Ordinal));

        var stale = await client.PostAsJsonAsync("/api/hooks/approve", new { workspaceRoot = _workspace, fingerprint = "0000" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var fingerprint = file.GetProperty("fingerprint").GetString();
        var ok = await client.PostAsJsonAsync("/api/hooks/approve", new { workspaceRoot = _workspace, fingerprint });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.True(WorkspaceFile(await ListAsync(client)).GetProperty("approved").GetBoolean());

        var revoked = await client.PostAsJsonAsync("/api/hooks/revoke", new { workspaceRoot = _workspace });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.False(WorkspaceFile(await ListAsync(client)).GetProperty("approved").GetBoolean());
    }

    [Fact]
    public async Task AHookCanBeTurnedOff_AndOn()
    {
        WorkspaceHooks("""{ "hooks": { "Stop": [ { "command": "node lint.js" } ] } }""");
        using var client = _factory.CreateClient();
        var key = WorkspaceFile(await ListAsync(client)).GetProperty("hooks")[0].GetProperty("key").GetString();

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/hooks/enabled", new { key, enabled = false })).StatusCode);
        Assert.False(WorkspaceFile(await ListAsync(client)).GetProperty("hooks")[0].GetProperty("enabled").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/hooks/enabled", new { key, enabled = true })).StatusCode);
        Assert.True(WorkspaceFile(await ListAsync(client)).GetProperty("hooks")[0].GetProperty("enabled").GetBoolean());
    }

    [Theory]
    [InlineData("GET", "/api/hooks")]
    [InlineData("POST", "/api/hooks/approve")]
    [InlineData("POST", "/api/hooks/revoke")]
    [InlineData("POST", "/api/hooks/enabled")]
    public async Task EveryHookRoute_NeedsTheSessionToken(string method, string path)
    {
        using var client = _factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST" ? JsonContent.Create(new { workspaceRoot = _workspace, fingerprint = "x", key = "k", enabled = true }) : null
        };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    public void Dispose()
    {
        try { Directory.Delete(_workspace, recursive: true); }
        catch (IOException) { }
    }
}
