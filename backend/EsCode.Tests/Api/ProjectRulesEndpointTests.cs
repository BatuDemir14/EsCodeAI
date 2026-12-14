using System.Net;
using System.Text.Json;

namespace EsCode.Tests.Api;

public sealed class ProjectRulesEndpointTests : IClassFixture<EsCodeApiFactory>
{
    private readonly EsCodeApiFactory _factory;

    public ProjectRulesEndpointTests(EsCodeApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ListsLoadedRuleFiles_WithoutTheirContent()
    {
        var workspace = Path.Combine(Path.GetTempPath(), $"escode-rules-api-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspace);
        try
        {
            File.WriteAllText(Path.Combine(workspace, "AGENTS.md"), "RULE-BODY-MUST-NOT-LEAK");
            File.WriteAllText(Path.Combine(workspace, "CLAUDE.md"), "second file");
            using var client = _factory.CreateClient();

            var response = await client.GetAsync($"/api/customize/project-rules?workspacePath={Uri.EscapeDataString(workspace)}");
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("RULE-BODY-MUST-NOT-LEAK", body);
            using var doc = JsonDocument.Parse(body);
            var files = doc.RootElement.GetProperty("files").EnumerateArray().ToList();
            Assert.Equal(["AGENTS.md", "CLAUDE.md"], files.Select(f => f.GetProperty("relativePath").GetString()!).ToArray());
            Assert.All(files, f => Assert.True(f.GetProperty("tokens").GetInt32() > 0));
            Assert.False(doc.RootElement.GetProperty("truncated").GetBoolean());
            Assert.Equal(6000, doc.RootElement.GetProperty("maxTotalTokens").GetInt32());
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public async Task WorkspaceWithoutRuleFiles_ReturnsAnEmptyList()
    {
        var workspace = Path.Combine(Path.GetTempPath(), $"escode-rules-api-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspace);
        try
        {
            using var client = _factory.CreateClient();

            var response = await client.GetAsync($"/api/customize/project-rules?workspacePath={Uri.EscapeDataString(workspace)}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(0, doc.RootElement.GetProperty("files").GetArrayLength());
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }
}
