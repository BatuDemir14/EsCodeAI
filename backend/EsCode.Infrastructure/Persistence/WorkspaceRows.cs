using Microsoft.Data.Sqlite;
using WorkspaceModel = EsCode.Domain.Entities.Workspace;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Row-level SQL for <c>workspaces</c> and <c>workspace_roots</c>, shared by the repository and the migration.</summary>
internal static class WorkspaceRows
{
    public static void Insert(SqliteConnection conn, SqliteTransaction tx, WorkspaceModel workspace)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO workspaces (id, name, created_at, updated_at) VALUES ($id, $name, $created, $updated);";
            cmd.Parameters.AddWithValue("$id", workspace.Id);
            cmd.Parameters.AddWithValue("$name", workspace.Name);
            cmd.Parameters.AddWithValue("$created", workspace.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$updated", workspace.UpdatedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        ReplaceRoots(conn, tx, workspace);
    }

    /// <summary>Rewrites the root rows of a workspace in list order and bumps its timestamp.</summary>
    public static void ReplaceRoots(SqliteConnection conn, SqliteTransaction tx, WorkspaceModel workspace)
    {
        using (var delete = conn.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM workspace_roots WHERE workspace_id = $wid;";
            delete.Parameters.AddWithValue("$wid", workspace.Id);
            delete.ExecuteNonQuery();
        }

        for (var position = 0; position < workspace.Roots.Count; position++)
        {
            var root = workspace.Roots[position];
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO workspace_roots (id, workspace_id, name, path, position) VALUES ($id, $wid, $name, $path, $pos);";
            insert.Parameters.AddWithValue("$id", root.Id);
            insert.Parameters.AddWithValue("$wid", workspace.Id);
            insert.Parameters.AddWithValue("$name", root.Name);
            insert.Parameters.AddWithValue("$path", root.Path);
            insert.Parameters.AddWithValue("$pos", position);
            insert.ExecuteNonQuery();
        }

        using var touch = conn.CreateCommand();
        touch.Transaction = tx;
        touch.CommandText = "UPDATE workspaces SET updated_at = $updated WHERE id = $wid;";
        touch.Parameters.AddWithValue("$updated", workspace.UpdatedAtUtc.ToString("O"));
        touch.Parameters.AddWithValue("$wid", workspace.Id);
        touch.ExecuteNonQuery();
    }

    public static List<WorkspaceModel> Read(SqliteConnection conn, string? workspaceId = null)
    {
        var workspaces = new List<WorkspaceModel>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = workspaceId is null
                ? "SELECT id, name, created_at, updated_at FROM workspaces ORDER BY updated_at DESC, id;"
                : "SELECT id, name, created_at, updated_at FROM workspaces WHERE id = $id;";
            if (workspaceId is not null) cmd.Parameters.AddWithValue("$id", workspaceId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                workspaces.Add(new WorkspaceModel
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    CreatedAtUtc = DateTime.Parse(reader.GetString(2)).ToUniversalTime(),
                    UpdatedAtUtc = DateTime.Parse(reader.GetString(3)).ToUniversalTime()
                });
            }
        }

        foreach (var workspace in workspaces)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, path FROM workspace_roots WHERE workspace_id = $wid ORDER BY position, id;";
            cmd.Parameters.AddWithValue("$wid", workspace.Id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                workspace.Roots.Add(new Domain.Entities.WorkspaceRoot
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    Path = reader.GetString(2)
                });
            }
        }

        return workspaces;
    }
}
