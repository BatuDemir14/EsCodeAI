namespace EsCode.Domain.Entities;

/// <summary>A set of project folders (roots) opened together. Root names are unique within the workspace.</summary>
public sealed class Workspace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public List<WorkspaceRoot> Roots { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Adds a root. The name defaults to the folder name; a name already used in this workspace gets a
    /// <c>-2</c>, <c>-3</c>… suffix.
    /// </summary>
    public WorkspaceRoot AddRoot(string path, string? name = null)
    {
        var root = new WorkspaceRoot
        {
            Name = MakeUniqueRootName(string.IsNullOrWhiteSpace(name) ? DefaultRootName(path) : SanitizeRootName(name)),
            Path = path
        };
        Roots.Add(root);
        return root;
    }

    public WorkspaceRoot? FindRootByName(string name) =>
        Roots.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    public WorkspaceRoot? FindRootById(string id) =>
        Roots.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal));

    /// <summary>An unsaved workspace over one folder, or over none when the path is empty.</summary>
    public static Workspace SingleRoot(string? path)
    {
        var workspace = new Workspace();
        if (!string.IsNullOrWhiteSpace(path))
        {
            workspace.AddRoot(path);
            workspace.Name = workspace.Roots[0].Name;
        }
        return workspace;
    }

    public static string DefaultRootName(string path)
    {
        var trimmed = (path ?? string.Empty).TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        return SanitizeRootName(cut >= 0 ? trimmed[(cut + 1)..] : trimmed);
    }

    private static string SanitizeRootName(string name)
    {
        var clean = name.Trim().Replace(':', '-').Replace('/', '-').Replace('\\', '-');
        return clean.Length == 0 ? "root" : clean;
    }

    private string MakeUniqueRootName(string baseName)
    {
        if (FindRootByName(baseName) is null) return baseName;
        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{baseName}-{suffix}";
            if (FindRootByName(candidate) is null) return candidate;
        }
    }
}
