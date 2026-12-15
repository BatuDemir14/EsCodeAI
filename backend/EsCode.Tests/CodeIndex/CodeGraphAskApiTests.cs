using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Tests.Api;

namespace EsCode.Tests.CodeIndex;

/// <summary>The "ask the graph" endpoint on the in-memory host: validation and the not-indexed status (no model is called).</summary>
public sealed class CodeGraphAskApiTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private readonly EsCodeApiFactory _factory;
    private readonly string _folder;

    public CodeGraphAskApiTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        _folder = Path.Combine(Path.GetTempPath(), "EsCodeGraphAsk_" + Guid.NewGuid().ToString("N")[..10]);
        SampleProject.Write(_folder, "src/app.ts", "export class App {}\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Ask_WithoutAQuestion_IsABadRequest()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/index/graph/ask", new { workspacePath = _folder, query = "App" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ask_OnAFolderWithoutIndex_ReturnsTheNotIndexedStatus()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/index/graph/ask", new { workspacePath = _folder, question = "Ne yapıyor?", query = "App" });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("not-indexed", body.GetProperty("status").GetString());
        Assert.Contains("İndeksle", body.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("answer").ValueKind);
    }

    [Fact]
    public async Task AskStream_OnAFolderWithoutIndex_EndsWithADoneEventCarryingTheStatus()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/index/graph/ask/stream", new { workspacePath = _folder, question = "Ne yapıyor?", query = "App" });

        response.EnsureSuccessStatusCode();
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n').Where(l => l.StartsWith("data: ", StringComparison.Ordinal)).ToList();
        var done = JsonElement.Parse(lines[^1]["data: ".Length..]);
        Assert.Equal("done", done.GetProperty("type").GetString());
        Assert.Equal("not-indexed", done.GetProperty("response").GetProperty("status").GetString());
    }
}
