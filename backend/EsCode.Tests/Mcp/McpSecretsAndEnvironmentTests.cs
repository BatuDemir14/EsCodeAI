using System.Net.Http.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Api;
using EsCode.Tests.Persistence;

namespace EsCode.Tests.Mcp;

/// <summary>
/// Secrets of MCP servers (encrypted in the database, masked in the API, blanked in the log), the scrubbed
/// environment of stdio servers and the schema migration of stored servers.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class McpSecretsAndEnvironmentTests
{
    private const string Secret = "sk-mcp-secret-value-7f3a9c";

    [Fact]
    public async Task EnvAndHeaderValues_AreEncryptedAtRest_MaskedOnRead_AndKeptWhenTheMaskIsSentBack()
    {
        await using var h = new McpManagerHarness();
        var saved = await h.Store.SaveAsync(new McpServerConfig
        {
            Name = "secret",
            Command = "x",
            Env = new() { ["API_KEY"] = Secret, ["EMPTY"] = "" }
        });
        await h.Store.SaveAsync(new McpServerConfig
        {
            Name = "remote",
            Transport = "http",
            Url = "https://mcp.example.test/",
            Headers = new() { ["Authorization"] = "Bearer " + Secret }
        });

        Assert.DoesNotContain(Secret, RawTable(h.Db, "mcp_servers"));
        var masked = await h.Store.GetMaskedAsync();
        Assert.Equal(IMcpServerConfigService.MaskedValue, masked.Single(s => s.Name == "secret").Env["API_KEY"]);
        Assert.Equal(string.Empty, masked.Single(s => s.Name == "secret").Env["EMPTY"]);
        Assert.Equal(IMcpServerConfigService.MaskedValue, masked.Single(s => s.Name == "remote").Headers["Authorization"]);

        // The client sends the masked value back unchanged: the stored secret stays.
        saved.Env = new() { ["API_KEY"] = IMcpServerConfigService.MaskedValue };
        await h.Store.SaveAsync(saved);
        var definition = (await h.Store.LoadDefinitionsAsync()).Single(d => d.Name == "secret");
        Assert.Equal(Secret, definition.Env["API_KEY"]);
    }

    [Fact]
    public async Task Api_MasksSecrets_AndRejectsInvalidServers()
    {
        using var factory = new EsCodeApiFactory();
        var client = factory.CreateClient();

        var save = await client.PostAsJsonAsync("/api/customize/mcp", new McpServerConfig
        {
            Name = "api-secret",
            Command = "definitely-not-a-command-escode",
            Env = new() { ["TOKEN"] = Secret }
        });
        save.EnsureSuccessStatusCode();
        Assert.DoesNotContain(Secret, await save.Content.ReadAsStringAsync());

        var list = await client.GetStringAsync("/api/customize/mcp");
        Assert.Contains("api-secret", list);
        Assert.DoesNotContain(Secret, list);
        Assert.Contains(IMcpServerConfigService.MaskedValue, list);

        var status = await client.GetStringAsync("/api/mcp/status");
        Assert.DoesNotContain(Secret, status);

        var bad = await client.PostAsJsonAsync("/api/customize/mcp", new McpServerConfig { Name = "bad", Command = "x", Env = new() { ["ESCODE_API_TOKEN"] = "x" } });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, bad.StatusCode);
        var badUrl = await client.PostAsJsonAsync("/api/customize/mcp", new McpServerConfig { Name = "bad2", Transport = "http", Url = "ftp://x" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, badUrl.StatusCode);
    }

    [Fact]
    public async Task StdioServer_GetsOnlyTheBaseAndConfiguredEnvironment()
    {
        const string canary = "ESCODE_MCP_CANARY_TOKEN";
        const string providerKey = "ANTHROPIC_API_KEY";
        var previousCanary = Environment.GetEnvironmentVariable(canary);
        var previousKey = Environment.GetEnvironmentVariable(providerKey);
        Environment.SetEnvironmentVariable(canary, "leaked-canary");
        Environment.SetEnvironmentVariable(providerKey, "leaked-provider-key");
        try
        {
            await using var h = new McpManagerHarness();
            var config = McpTestSupport.StdioServer("envcheck");
            config.Env = new() { ["CONFIGURED_VAR"] = "configured-value", ["FAKE_ECHO_TO_STDERR"] = Secret };
            var runtime = await h.StartUserServerAsync(config);

            async Task<string> Env(string name) =>
                McpTestSupport.TextOf(await runtime.CallAsync("env", new() { ["name"] = name }, CancellationToken.None));

            Assert.Equal("<unset>", await Env(canary));
            Assert.Equal("<unset>", await Env(providerKey));
            Assert.Equal("configured-value", await Env("CONFIGURED_VAR"));
            Assert.NotEqual("<unset>", await Env("PATH"));

            // A configured secret printed by the server is blanked in the log the panel shows.
            await McpTestSupport.Eventually(() => h.Manager.GetLog(runtime.Definition.Key).Any(l => l.Contains("secret is")));
            Assert.DoesNotContain(h.Manager.GetLog(runtime.Definition.Key), l => l.Contains(Secret));
            Assert.Contains(h.Manager.GetLog(runtime.Definition.Key), l => l.Contains("secret is ***"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(canary, previousCanary);
            Environment.SetEnvironmentVariable(providerKey, previousKey);
        }
    }

    [Fact]
    public async Task Migration4_RewritesStoredServers_AndKeepsTheirData()
    {
        using var temp = new TempDatabase();
        var db = new SqliteConnectionFactory(temp.Path);
        Assert.Equal(3, new SchemaMigrator(db).MigrateTo(3));
        using (var conn = db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO mcp_servers (id, json_value) VALUES
                  ('m1', '{"id":"m1","name":"files","transport":"stdio","commandOrUrl":"npx","arguments":"-y \"@scope/server files\" /tmp","isEnabled":false}'),
                  ('m2', '{"id":"m2","name":"remote","transport":"http","commandOrUrl":"https://mcp.example.test/mcp","arguments":"","isEnabled":true}');
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Equal(SchemaMigrator.LatestVersion, new SchemaMigrator(db).Migrate());

        var servers = await new CustomizationRepository(db).GetMcpServersAsync();
        var files = servers.Single(s => s.Id == "m1");
        Assert.Equal("files", files.Name);
        Assert.Equal("npx", files.Command);
        Assert.Equal(["-y", "@scope/server files", "/tmp"], files.Args);
        Assert.False(files.IsEnabled);
        var remote = servers.Single(s => s.Id == "m2");
        Assert.Equal("http", remote.Transport);
        Assert.Equal("https://mcp.example.test/mcp", remote.Url);
        Assert.True(remote.IsEnabled);
        Assert.Contains("mcp_workspace_approvals", RawTable(db, "sqlite_master"));
    }

    private static string RawTable(SqliteConnectionFactory db, string table)
    {
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = table == "sqlite_master" ? "SELECT group_concat(name, ',') FROM sqlite_master;" : $"SELECT group_concat(json_value, '\n') FROM {table};";
        return cmd.ExecuteScalar() as string ?? string.Empty;
    }
}
