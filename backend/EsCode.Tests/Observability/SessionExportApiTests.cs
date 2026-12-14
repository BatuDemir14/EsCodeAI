using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models.Observability;
using EsCode.Domain.Entities;
using EsCode.Tests.Api;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Observability;

/// <summary>
/// The export route end to end (issue #59): every kind of secret the app stores or a conversation may contain is
/// planted, and none of it may appear in the JSON or the Markdown. The routes need the session token.
/// </summary>
public sealed class SessionExportApiTests : IClassFixture<EsCodeApiFactory>
{
    private const string ProviderKey = "sk-ant-api03-FAKE-ProviderKeyStoredInTheApp-FAKE00";
    private const string CustomProviderKey = "FAKE-plain-custom-key-without-prefix-00";
    private const string WebSearchKey = "FAKE-websearch-key-00112233";
    private const string McpEnvSecret = "mcp-env-secret-value-4455";
    private const string McpHeaderSecret = "mcp-header-token-7788990011";
    private const string HookSecret = "hook-env-secret-value-1122";
    private const string DbPassword = "Db-Passw0rd-!";
    private const string EnvFileValue = "only-in-dotenv-file-5566";

    private readonly EsCodeApiFactory _factory;

    public SessionExportApiTests(EsCodeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Export_ContainsNoPlantedSecret_InEitherFormat()
    {
        using var client = _factory.CreateClient();
        var sp = _factory.Services;
        var settings = sp.GetRequiredService<ISettingsService>();
        await settings.SaveProviderAsync(new LlmProviderConfig { Id = "anthropic-test", Name = "Anthropic", IsLocal = false }, ProviderKey);
        await settings.SaveProviderAsync(new LlmProviderConfig { Id = "custom-test", Name = "Custom", IsLocal = false }, CustomProviderKey);
        sp.GetRequiredService<IWebSearchSettingsStore>().Save("brave", WebSearchKey);
        await sp.GetRequiredService<IMcpServerConfigService>().SaveAsync(new McpServerConfig
        {
            Name = "export-test",
            Transport = "http",
            Url = "https://mcp.example.test/",
            Headers = new() { ["Authorization"] = "Bearer " + McpHeaderSecret }
        });
        await sp.GetRequiredService<IMcpServerConfigService>().SaveAsync(new McpServerConfig
        {
            Name = "export-test-stdio",
            Command = "x",
            Env = new() { ["SOME_SETTING"] = McpEnvSecret }
        });
        Directory.CreateDirectory(_factory.DataDirectory);
        File.WriteAllText(Path.Combine(_factory.DataDirectory, "hooks.json"),
            $$"""{ "hooks": { "Stop": [ { "command": "notify", "env": { "SLACK_TOKEN": "{{HookSecret}}" } } ] } }""");

        var sessionId = "export-" + Guid.NewGuid().ToString("N")[..8];
        var chats = sp.GetRequiredService<IChatRepository>();
        await chats.CreateOrUpdateSessionAsync(new ChatSession { Id = sessionId, Title = "Export test", WorkspacePath = Path.GetTempPath() });
        var everything =
            $"keys {ProviderKey} {CustomProviderKey} {WebSearchKey} {McpEnvSecret} {McpHeaderSecret} {HookSecret} " +
            $"token {EsCodeApiFactory.TestToken} conn Server=x;Password={DbPassword}; url postgres://u:{DbPassword}@h/db";
        await chats.AppendMessageAsync(new ChatMessage { SessionId = sessionId, Role = "user", Content = everything });
        var assistant = new ChatMessage
        {
            SessionId = sessionId,
            Role = "assistant",
            Content = "Done: " + everything,
            ToolCalls =
            [
                new ToolExecutionRecord { ToolName = "read_file", ArgumentsJson = "{\"path\":\".env\"}", ResultContent = $"OPENAI_KEY=x\nOTHER={EnvFileValue}" },
                new ToolExecutionRecord { ToolName = "run_terminal", ArgumentsJson = $"{{\"command\":\"curl -H 'Authorization: Bearer {McpHeaderSecret}'\"}}", ResultContent = everything }
            ]
        };
        await chats.AppendMessageAsync(assistant);
        await sp.GetRequiredService<ITurnTraceRepository>().SaveAsync(new TurnTraceRecord
        {
            SessionId = sessionId,
            UserMessageId = "u",
            AssistantMessageId = assistant.Id,
            StartedAtUtc = DateTime.UtcNow,
            ErrorMessage = everything,
            ToolCalls = [new ToolCallTrace { Name = "run_terminal", ArgumentsPreview = everything, ResultPreview = everything }],
            Events = [new TurnTraceEvent(1, "notice", everything)]
        }, []);

        var response = await client.GetAsync($"/api/chat/sessions/{sessionId}/export");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var files = (await response.Content.ReadFromJsonAsync<SessionExportFiles>())!;

        foreach (var secret in new[] { ProviderKey, CustomProviderKey, WebSearchKey, McpEnvSecret, McpHeaderSecret, HookSecret, EsCodeApiFactory.TestToken, DbPassword, EnvFileValue })
        {
            Assert.DoesNotContain(secret, files.Json, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, files.Markdown, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("SQLite format", files.Json, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(files.Json);
        var root = doc.RootElement;
        Assert.Equal("escode.session-export", root.GetProperty("schemaName").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(2, root.GetProperty("messages").GetArrayLength());
        Assert.Equal(1, root.GetProperty("traces").GetArrayLength());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("app").GetProperty("os").GetString()));
        Assert.Contains(root.GetProperty("settings").GetProperty("providers").EnumerateArray(), p => p.GetProperty("hasApiKey").GetBoolean());
        Assert.Contains(EsCode.Application.Services.Observability.SessionExportBuilder.EnvFileOmitted, files.Json, StringComparison.Ordinal);
        Assert.StartsWith("escode-oturum-", files.FileBaseName, StringComparison.Ordinal);
        Assert.Contains("# EsCode oturum dökümü", files.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TraceAndExportRoutes_NeedTheSessionToken_AndAnswer404ForUnknownIds()
    {
        using var anonymous = _factory.CreateAnonymousClient();
        foreach (var path in new[] { "/api/chat/messages/x/trace", "/api/chat/sessions/x/traces", "/api/chat/sessions/x/export" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        }

        using var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/chat/messages/unknown/trace")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/chat/sessions/unknown/traces")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/chat/sessions/unknown/export")).StatusCode);
    }
}
