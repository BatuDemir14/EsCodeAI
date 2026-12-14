using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Tests.LanguageServers;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Api;

/// <summary>The diagnostics routes against the in-memory API with the fake language server (never a real one).</summary>
public sealed class DiagnosticsApiTests : IDisposable
{
    private readonly EsCodeApiFactory _factory = new() { LanguageServers = FakeServer.Options(FakeServer.TypeScript()) };
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "escode-diag-api-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    private string Query(string? path = null) =>
        "workspacePath=" + Uri.EscapeDataString(_root) + (path is null ? string.Empty : "&path=" + Uri.EscapeDataString(path));

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    private static string StateOf(JsonElement status) =>
        status.GetProperty("servers").EnumerateArray().Single(s => s.GetProperty("language").GetString() == "typescript").GetProperty("state").GetString()!;

    [Fact]
    public async Task OpenUnderAsk_NeedsApproval_ThenStart_Diagnostics_Stream_AndStop()
    {
        File.WriteAllText(Path.Combine(_root, "a.ts"), "ok\nERROR\n");
        using var client = _factory.CreateClient();

        // Default policy "ask": opening a file starts nothing.
        var opened = await JsonAsync(await client.PostAsJsonAsync("/api/diagnostics/documents", new { workspacePath = _root, path = "a.ts" }));
        Assert.Equal("approval_required", StateOf(opened));

        // Stream first, so the diagnostics event of the start is seen.
        using var streamCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/diagnostics/stream");
        using var stream = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, streamCts.Token);
        Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await stream.Content.ReadAsStreamAsync(streamCts.Token));
        Assert.Equal(": connected", await reader.ReadLineAsync(streamCts.Token));

        var started = await JsonAsync(await client.PostAsJsonAsync("/api/diagnostics/servers/start", new { workspacePath = _root, language = "typescript" }));
        Assert.Contains(StateOf(started), new[] { "starting", "running" });
        await JsonAsync(await client.PostAsJsonAsync("/api/diagnostics/documents", new { workspacePath = _root, path = "a.ts" }));

        JsonElement? diagnosticsEvent = null;
        while (diagnosticsEvent is null)
        {
            var line = await reader.ReadLineAsync(streamCts.Token);
            Assert.NotNull(line);
            if (!line!.StartsWith("data: ", StringComparison.Ordinal)) continue;
            var evt = JsonElement.Parse(line["data: ".Length..]);
            if (evt.GetProperty("type").GetString() == "diagnostics") diagnosticsEvent = evt;
        }
        Assert.Equal("a.ts", diagnosticsEvent.Value.GetProperty("path").GetString());
        var streamed = diagnosticsEvent.Value.GetProperty("diagnostics")[0];
        Assert.Equal((2, 1, "error"), (streamed.GetProperty("line").GetInt32(), streamed.GetProperty("column").GetInt32(), streamed.GetProperty("severity").GetString()));

        var snapshot = await JsonAsync(await client.GetAsync("/api/diagnostics?" + Query("a.ts")));
        var file = Assert.Single(snapshot.GetProperty("files").EnumerateArray());
        Assert.Equal("a.ts", file.GetProperty("path").GetString());
        Assert.Equal("Fake error on line 2", file.GetProperty("diagnostics")[0].GetProperty("message").GetString());
        Assert.Equal("running", StateOf(await JsonAsync(await client.GetAsync("/api/diagnostics/status?" + Query()))));

        var stopped = await client.PostAsJsonAsync("/api/diagnostics/servers/stop", new { workspacePath = _root });
        Assert.Equal(HttpStatusCode.NoContent, stopped.StatusCode);
        Assert.Empty((await JsonAsync(await client.GetAsync("/api/diagnostics?" + Query()))).GetProperty("files").EnumerateArray());
    }

    [Fact]
    public async Task BadRequests_AreRejected_AndTheRoutesNeedTheToken()
    {
        using var client = _factory.CreateClient();
        using var anonymous = _factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/diagnostics")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/diagnostics/status?workspacePath=" + Uri.EscapeDataString(Path.Combine(_root, "missing")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/diagnostics/servers/start", new { workspacePath = _root, language = "cobol" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/diagnostics?" + Query())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/diagnostics/servers/start", new { workspacePath = _root, language = "typescript" })).StatusCode);
        Assert.Null((await _factory.Services.GetRequiredService<ILanguageServerManager>().GetStatusAsync(_root)).Single().ProcessId);
    }

    public void Dispose()
    {
        _factory.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }
}
