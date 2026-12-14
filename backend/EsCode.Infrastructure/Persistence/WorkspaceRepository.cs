using EsCode.Application.Interfaces;
using Microsoft.Data.Sqlite;
using WorkspaceModel = EsCode.Domain.Entities.Workspace;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Workspaces and their roots (workspaces, workspace_roots).</summary>
public sealed class WorkspaceRepository : IWorkspaceRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly Lock _writeLock = new();

    public WorkspaceRepository(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public Task<List<WorkspaceModel>> GetAllAsync(CancellationToken ct = default)
    {
        using var conn = _db.OpenConnection();
        return Task.FromResult(WorkspaceRows.Read(conn));
    }

    public Task<WorkspaceModel?> GetAsync(string workspaceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(workspaceId)) return Task.FromResult<WorkspaceModel?>(null);
        using var conn = _db.OpenConnection();
        return Task.FromResult(WorkspaceRows.Read(conn, workspaceId).FirstOrDefault());
    }

    public Task<WorkspaceModel> CreateAsync(string? name, IReadOnlyList<string> rootPaths, CancellationToken ct = default)
    {
        var workspace = new WorkspaceModel();
        foreach (var path in rootPaths ?? [])
        {
            AddValidatedRoot(workspace, path, name: null);
        }

        workspace.Name = !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : workspace.Roots.FirstOrDefault()?.Name ?? "Workspace";

        lock (_writeLock)
        {
            using var conn = _db.OpenConnection();
            using var tx = conn.BeginTransaction();
            WorkspaceRows.Insert(conn, tx, workspace);
            tx.Commit();
        }

        return Task.FromResult(workspace);
    }

    public Task<bool> DeleteAsync(string workspaceId, CancellationToken ct = default)
    {
        lock (_writeLock)
        {
            using var conn = _db.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE chat_sessions SET workspace_id = NULL WHERE workspace_id = $id;
                DELETE FROM workspace_roots WHERE workspace_id = $id;
                DELETE FROM workspaces WHERE id = $id;
                SELECT changes();
                """;
            cmd.Parameters.AddWithValue("$id", workspaceId);
            var deleted = Convert.ToInt32(cmd.ExecuteScalar()) > 0;
            tx.Commit();
            return Task.FromResult(deleted);
        }
    }

    public Task<WorkspaceModel> AddRootAsync(string workspaceId, string path, string? name = null, CancellationToken ct = default)
    {
        lock (_writeLock)
        {
            using var conn = _db.OpenConnection();
            var workspace = Load(conn, workspaceId);
            AddValidatedRoot(workspace, path, name);
            Save(conn, workspace);
            return Task.FromResult(workspace);
        }
    }

    public Task<WorkspaceModel> RemoveRootAsync(string workspaceId, string rootId, CancellationToken ct = default)
    {
        lock (_writeLock)
        {
            using var conn = _db.OpenConnection();
            var workspace = Load(conn, workspaceId);
            var root = workspace.FindRootById(rootId)
                ?? throw new KeyNotFoundException($"Root '{rootId}' not found in workspace '{workspaceId}'.");
            workspace.Roots.Remove(root);
            Save(conn, workspace);
            return Task.FromResult(workspace);
        }
    }

    public Task<WorkspaceModel> GetOrCreateForPathAsync(string path, CancellationToken ct = default)
    {
        var canonical = CanonicalFolder(path);
        lock (_writeLock)
        {
            using var conn = _db.OpenConnection();
            var existing = WorkspaceRows.Read(conn).FirstOrDefault(w =>
                w.Roots.Count == 1 && SameFolder(w.Roots[0].Path, canonical));
            if (existing is not null) return Task.FromResult(existing);

            var workspace = WorkspaceModel.SingleRoot(canonical);
            using var tx = conn.BeginTransaction();
            WorkspaceRows.Insert(conn, tx, workspace);
            tx.Commit();
            return Task.FromResult(workspace);
        }
    }

    private static void AddValidatedRoot(WorkspaceModel workspace, string path, string? name)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException($"A workspace root must be an absolute folder path: '{path}'.");
        }

        var canonical = CanonicalFolder(path);
        if (!Directory.Exists(canonical))
        {
            throw new DirectoryNotFoundException($"Workspace root folder does not exist: '{canonical}'.");
        }

        if (workspace.Roots.Any(r => SameFolder(r.Path, canonical)))
        {
            throw new ArgumentException($"Folder '{canonical}' is already a root of this workspace.");
        }

        workspace.AddRoot(canonical, name);
    }

    private static string CanonicalFolder(string path)
    {
        var full = Path.GetFullPath(path);
        var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 || trimmed.EndsWith(':') ? full : trimmed;
    }

    private static bool SameFolder(string storedPath, string canonical) =>
        string.Equals(WorkspaceSchemaMigration.FolderKey(storedPath), canonical, StringComparison.OrdinalIgnoreCase);

    private static WorkspaceModel Load(SqliteConnection conn, string workspaceId) =>
        WorkspaceRows.Read(conn, workspaceId).FirstOrDefault()
        ?? throw new KeyNotFoundException($"Workspace '{workspaceId}' not found.");

    private static void Save(SqliteConnection conn, WorkspaceModel workspace)
    {
        workspace.UpdatedAtUtc = DateTime.UtcNow;
        using var tx = conn.BeginTransaction();
        WorkspaceRows.ReplaceRoots(conn, tx, workspace);
        tx.Commit();
    }
}
