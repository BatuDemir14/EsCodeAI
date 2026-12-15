using EsCode.Domain.Entities;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Workspaces;

namespace EsCode.Tests.Persistence;

public sealed class WorkspaceRepositoryTests : IDisposable
{
    private readonly TempDatabase _temp = new();
    private readonly TwoRootWorkspace _folders = new();
    private readonly SqliteConnectionFactory _db;
    private readonly WorkspaceRepository _repo;

    public WorkspaceRepositoryTests()
    {
        _db = _temp.CreateInitialized();
        _repo = new WorkspaceRepository(_db);
    }

    public void Dispose()
    {
        _temp.Dispose();
        _folders.Dispose();
    }

    [Fact]
    public async Task Create_StoresRootsInOrder_AndNamesTheWorkspaceAfterTheFirstFolder()
    {
        var created = await _repo.CreateAsync(null, [_folders.ApiPath + Path.DirectorySeparatorChar, _folders.MobilPath]);

        var loaded = await _repo.GetAsync(created.Id);
        Assert.Equal("api", loaded!.Name);
        Assert.Equal(new[] { "api", "mobil" }, loaded.Roots.Select(r => r.Name).ToArray());
        Assert.Equal(new[] { _folders.ApiPath, _folders.MobilPath }, loaded.Roots.Select(r => r.Path).ToArray());
        Assert.Equal(created.Roots.Select(r => r.Id), loaded.Roots.Select(r => r.Id));
        Assert.Contains(await _repo.GetAllAsync(), w => w.Id == created.Id);
    }

    [Fact]
    public async Task AddRoot_GivesARepeatedFolderNameASuffix_AndRemoveRootDropsOnlyThatRoot()
    {
        var otherApi = Path.Combine(_folders.BaseDir, "legacy", "api");
        Directory.CreateDirectory(otherApi);
        var workspace = await _repo.CreateAsync("shop", [_folders.ApiPath]);

        var withSecond = await _repo.AddRootAsync(workspace.Id, otherApi);
        var withThird = await _repo.AddRootAsync(workspace.Id, _folders.MobilPath, "app");

        Assert.Equal(new[] { "api", "api-2" }, withSecond.Roots.Select(r => r.Name).ToArray());
        Assert.Equal(new[] { "api", "api-2", "app" }, (await _repo.GetAsync(workspace.Id))!.Roots.Select(r => r.Name).ToArray());

        var afterRemove = await _repo.RemoveRootAsync(workspace.Id, withThird.Roots[1].Id);
        Assert.Equal(new[] { "api", "app" }, afterRemove.Roots.Select(r => r.Name).ToArray());
        Assert.Equal(new[] { "api", "app" }, (await _repo.GetAsync(workspace.Id))!.Roots.Select(r => r.Name).ToArray());
        Assert.True(Directory.Exists(otherApi), "removing a root must not touch the folder");
    }

    [Fact]
    public async Task InvalidRoots_AreRejected()
    {
        var workspace = await _repo.CreateAsync("shop", [_folders.ApiPath]);

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            _repo.AddRootAsync(workspace.Id, Path.Combine(_folders.BaseDir, "missing")));
        await Assert.ThrowsAsync<ArgumentException>(() => _repo.AddRootAsync(workspace.Id, "relative/folder"));
        await Assert.ThrowsAsync<ArgumentException>(() => _repo.AddRootAsync(workspace.Id, "  "));
        await Assert.ThrowsAsync<ArgumentException>(() => _repo.AddRootAsync(workspace.Id, _folders.ApiPath + Path.DirectorySeparatorChar));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _repo.AddRootAsync("nope", _folders.MobilPath));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _repo.RemoveRootAsync(workspace.Id, "nope"));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            _repo.CreateAsync("bad", [_folders.ApiPath, Path.Combine(_folders.BaseDir, "missing")]));

        Assert.Single((await _repo.GetAsync(workspace.Id))!.Roots);
        Assert.DoesNotContain(await _repo.GetAllAsync(), w => w.Name == "bad");
    }

    [Fact]
    public async Task GetOrCreateForPath_ReusesTheSingleRootWorkspaceOfAFolder()
    {
        var multi = await _repo.CreateAsync("shop", [_folders.ApiPath, _folders.MobilPath]);

        var first = await _repo.GetOrCreateForPathAsync(_folders.ApiPath);
        var again = await _repo.GetOrCreateForPathAsync(_folders.ApiPath + Path.DirectorySeparatorChar);

        Assert.NotEqual(multi.Id, first.Id);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(_folders.ApiPath, Assert.Single(first.Roots).Path);
        Assert.Equal(2, (await _repo.GetAllAsync()).Count);
    }

    [Fact]
    public async Task Delete_RemovesWorkspaceAndRoots_AndUnbindsItsSessions()
    {
        var workspace = await _repo.CreateAsync("shop", [_folders.ApiPath, _folders.MobilPath]);
        var sessions = new ChatSessionRepository(_db);
        await sessions.CreateOrUpdateSessionAsync(new ChatSession { Id = "s1", WorkspacePath = _folders.ApiPath, WorkspaceId = workspace.Id });
        Assert.Equal(workspace.Id, (await sessions.GetSessionAsync("s1"))!.WorkspaceId);
        Assert.Contains(await sessions.GetSessionsForWorkspaceAsync(workspace.Id), s => s.Id == "s1");

        Assert.True(await _repo.DeleteAsync(workspace.Id));
        Assert.False(await _repo.DeleteAsync(workspace.Id));

        Assert.Null(await _repo.GetAsync(workspace.Id));
        var session = await sessions.GetSessionAsync("s1");
        Assert.NotNull(session);
        Assert.Null(session!.WorkspaceId);
        Assert.True(Directory.Exists(_folders.ApiPath));
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM workspace_roots;";
        Assert.Equal(0L, cmd.ExecuteScalar());
    }
}
