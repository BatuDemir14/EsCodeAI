using System.Net;
using System.Net.Http.Json;
using System.Text;
using EsCode.Application.Models;
using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Security;
using EsCode.Tests.Api;

namespace EsCode.Tests.Web;

public sealed class WebSearchSettingsTests : IClassFixture<EsCodeApiFactory>, IDisposable
{
    private const string Key = "BSA-test-key-that-must-never-leak-123";
    private readonly EsCodeApiFactory _factory;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "escode-websearch-" + Guid.NewGuid().ToString("N")[..10]);

    public WebSearchSettingsTests(EsCodeApiFactory factory)
    {
        _factory = factory;
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Repository_IsOffByDefault_AndStoresTheKeyEncryptedOnly()
    {
        var dbPath = Path.Combine(_tempDir, "state.db");
        var repo = new WebSearchSettingsRepository(
            SqliteConnectionFactory.CreateInitialized(dbPath), LocalSecretProtector.CreateDefault(_tempDir));

        var initial = repo.Get();
        Assert.Equal(WebSearchProviderIds.None, initial.Provider);
        Assert.False(initial.IsConfigured);

        var saved = repo.Save(WebSearchProviderIds.Brave, Key);
        Assert.True(saved.IsConfigured);
        Assert.Equal(Key, repo.GetApiKey(WebSearchProviderIds.Brave));
        Assert.DoesNotContain(Key, saved.ToString());

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(_tempDir, "state.db*"))
        {
            var bytes = File.ReadAllBytes(file);
            Assert.DoesNotContain(Key, Encoding.UTF8.GetString(bytes));
            Assert.DoesNotContain(Key, Encoding.Unicode.GetString(bytes));
        }

        // A fresh repository over the same database reads the same state (no cache-only setting).
        var reopened = new WebSearchSettingsRepository(
            SqliteConnectionFactory.CreateInitialized(dbPath), LocalSecretProtector.CreateDefault(_tempDir));
        Assert.Equal(Key, reopened.GetApiKey(WebSearchProviderIds.Brave));

        reopened.Save(WebSearchProviderIds.Brave, string.Empty);
        Assert.False(reopened.Get().IsConfigured);
        Assert.Equal(string.Empty, reopened.GetApiKey(WebSearchProviderIds.Brave));
        Assert.Throws<ArgumentException>(() => reopened.Save("https://evil.example", "k"));
    }

    [Fact]
    public async Task Api_SavesTheKey_ButNeverReturnsIt_NorWritesItToTheAuditLog()
    {
        using var client = _factory.CreateClient();

        var before = await client.GetStringAsync("/api/web-search/settings");
        Assert.Contains("\"provider\":\"none\"", before);
        Assert.Contains("\"enabled\":false", before);

        var put = await client.PutAsJsonAsync("/api/web-search/settings", new { provider = "brave", apiKey = Key });
        var putBody = await put.Content.ReadAsStringAsync();
        var after = await client.GetStringAsync("/api/web-search/settings");
        var audit = await client.GetStringAsync("/api/settings/audit?limit=500");
        var keepKey = await client.PutAsJsonAsync("/api/web-search/settings", new { provider = "brave", apiKey = (string?)null });
        var keepBody = await keepKey.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Contains("\"enabled\":true", putBody);
        Assert.Contains("\"providersWithKey\":[\"brave\"]", after);
        Assert.Contains("\"enabled\":true", keepBody);
        foreach (var text in new[] { putBody, after, audit, keepBody })
        {
            Assert.DoesNotContain(Key, text);
            Assert.DoesNotContain(Key[^8..], text); // not even a masked tail
        }

        var unknown = await client.PutAsJsonAsync("/api/web-search/settings", new { provider = "http://127.0.0.1", apiKey = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var off = await client.PutAsJsonAsync("/api/web-search/settings", new { provider = "none", apiKey = (string?)null });
        Assert.Contains("\"enabled\":false", await off.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Api_RequiresTheSessionToken()
    {
        using var anonymous = _factory.CreateAnonymousClient();

        var get = await anonymous.GetAsync("/api/web-search/settings");
        var put = await anonymous.PutAsJsonAsync("/api/web-search/settings", new { provider = "brave", apiKey = Key });

        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Checkpoints.CheckpointTestSupport.DeleteDirectory(_tempDir);
        }
        catch (IOException)
        {
            // Ignore temp cleanup lock
        }
    }
}
