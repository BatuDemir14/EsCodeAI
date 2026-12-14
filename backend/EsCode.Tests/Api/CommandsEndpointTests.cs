using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace EsCode.Tests.Api;

/// <summary><c>GET /api/commands</c> against temp folders and the test host's own data directory.</summary>
public sealed class CommandsEndpointTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), $"escode-commands-api-{Guid.NewGuid():N}");

    public CommandsEndpointTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode", "commands"));
    }

    private void WorkspaceCommand(string fileName, string text) =>
        File.WriteAllText(Path.Combine(_workspace, ".escode", "commands", fileName), text);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement Command(JsonElement body, string name) =>
        body.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

    [Fact]
    public async Task ByWorkspaceId_ReturnsTheCommandsOfTheTempFolder_WithoutTheirText()
    {
        WorkspaceCommand("fix-tests.md", "---\ndescription: Testleri düzelt\nmode: debug\n---\nCOMMAND-BODY-MUST-NOT-LEAK $ARGUMENTS");
        WorkspaceCommand("broken.md", "---\ndescription: never closed");
        using var client = _factory.CreateClient();
        var created = await client.PostAsJsonAsync("/api/workspaces", new { name = "cmds", paths = new[] { _workspace } });
        var workspaceId = JsonElement.Parse(await created.Content.ReadAsStringAsync()).GetProperty("id").GetString()!;

        var response = await client.GetAsync($"/api/commands?workspaceId={Uri.EscapeDataString(workspaceId)}");
        var raw = await response.Content.ReadAsStringAsync();
        var body = await JsonAsync(response);

        Assert.DoesNotContain("COMMAND-BODY-MUST-NOT-LEAK", raw);
        var fix = Command(body, "fix-tests");
        Assert.Equal("Testleri düzelt", fix.GetProperty("description").GetString());
        Assert.Equal("workspace", fix.GetProperty("source").GetString());
        Assert.Equal("debug", fix.GetProperty("mode").GetString());
        Assert.True(fix.GetProperty("acceptsArguments").GetBoolean());
        Assert.Equal("builtin", Command(body, "review").GetProperty("source").GetString());
        Assert.Equal("builtin", Command(body, "init").GetProperty("source").GetString());
        var problem = Assert.Single(body.GetProperty("problems").EnumerateArray());
        Assert.Equal(".escode/commands/broken.md", problem.GetProperty("file").GetString());
    }

    [Fact]
    public async Task ByWorkspacePath_ListsUserCommands_AndAWorkspaceCommandOfTheSameNameAsShadowed()
    {
        var userDir = Path.Combine(_factory.DataDirectory, "commands");
        Directory.CreateDirectory(userDir);
        File.WriteAllText(Path.Combine(userDir, "standup.md"), "Write my standup.");
        WorkspaceCommand("standup.md", "Project standup.");
        try
        {
            using var client = _factory.CreateClient();

            var body = await JsonAsync(await client.GetAsync($"/api/commands?workspacePath={Uri.EscapeDataString(_workspace)}"));

            // Name collision: the user's command keeps the name, the project's is listed shadowed under a qualified name.
            var shadowed = Command(body, "workspace:standup");
            Assert.Equal("workspace", shadowed.GetProperty("source").GetString());
            Assert.Equal("user", shadowed.GetProperty("shadowedBy").GetString());
            Assert.Equal("user", Command(body, "standup").GetProperty("source").GetString());
            Assert.Equal(JsonValueKind.Null, Command(body, "standup").GetProperty("shadowedBy").ValueKind);
        }
        finally
        {
            Directory.Delete(userDir, recursive: true);
        }
    }

    [Fact]
    public async Task UnknownWorkspaceId_Is404_AndNoTokenIs401()
    {
        using var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/commands?workspaceId=nope")).StatusCode);

        using var anonymous = _factory.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/commands")).StatusCode);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }
}
