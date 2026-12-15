using System.Net.Http.Headers;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Infrastructure.Checkpoints;
using EsCode.Infrastructure.LanguageServers;
using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EsCode.Tests.Api;

/// <summary>
/// Hosts the real API in memory against a throwaway database so tests never touch user data.
/// The session-token check stays on: clients from <c>CreateClient()</c> send <see cref="TestToken"/> the way the
/// desktop app does, and <see cref="CreateAnonymousClient"/> gives one that sends no token.
/// </summary>
public sealed class EsCodeApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"escode-api-test-{Guid.NewGuid():N}.db");

    private readonly string _keyDirectory =
        Path.Combine(Path.GetTempPath(), $"escode-api-test-keys-{Guid.NewGuid():N}");

    /// <summary>Checkpoint snapshots of this host; never the user's application data.</summary>
    public string CheckpointDirectory { get; } =
        Path.Combine(Path.GetTempPath(), $"escode-api-test-checkpoints-{Guid.NewGuid():N}");

    /// <summary>Application data directory of this host (code indexes live below it). Never the user's real one.</summary>
    public string DataDirectory { get; } =
        Path.Combine(Path.GetTempPath(), $"escode-api-test-data-{Guid.NewGuid():N}");

    /// <summary>Language-server options of this host; off unless a test configures servers (no real server starts by accident).</summary>
    public LanguageServerOptions LanguageServers { get; init; } = LanguageServerOptions.Disabled;

    /// <summary>Synthetic token for this in-memory host only.</summary>
    public const string TestToken = "test-session-token-0123456789abcdef0123456789abcdef";

    public HttpClient CreateAnonymousClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = null;
        return client;
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAppDataPaths>();
            services.AddSingleton<IAppDataPaths>(new AppDataPaths(DataDirectory, isOverridden: true));
            services.RemoveAll<SqliteConnectionFactory>();
            services.AddSingleton(_ => SqliteConnectionFactory.CreateInitialized(_databasePath));
            services.RemoveAll<ISecretProtector>();
            services.AddSingleton<ISecretProtector>(_ => LocalSecretProtector.CreateDefault(_keyDirectory));
            services.RemoveAll<CheckpointStoreOptions>();
            services.AddSingleton(new CheckpointStoreOptions { RootDirectory = CheckpointDirectory });
            services.RemoveAll<LanguageServerOptions>();
            services.AddSingleton(LanguageServers);
            services.RemoveAll<ApiSessionToken>();
            services.AddSingleton(new ApiSessionToken(TestToken));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_databasePath + suffix); } catch (IOException) { }
        }

        foreach (var directory in new[] { _keyDirectory, DataDirectory })
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Checkpoints.CheckpointTestSupport.DeleteDirectory(CheckpointDirectory);
    }
}
