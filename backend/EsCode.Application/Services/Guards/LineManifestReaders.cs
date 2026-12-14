namespace EsCode.Application.Services.Guards;

/// <summary>
/// Manifests read line by line (documented in issue #52 as acceptable for these formats):
/// <c>pyproject.toml</c> and <c>Cargo.toml</c> on top of <see cref="TomlLineReader"/>, <c>go.mod</c> and <c>setup.cfg</c>.
/// Each returns null when the text does not fit the format, so the guard asks instead of guessing.
/// </summary>
internal static class LineManifestReaders
{
    private static readonly HashSet<string> CargoDependencyTables = new(StringComparer.Ordinal)
    {
        "dependencies", "dev-dependencies", "build-dependencies"
    };

    public static ManifestSnapshot? ReadPyProject(string text)
    {
        var toml = TomlLineReader.Read(text);
        if (toml is null) return null;

        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in toml)
        {
            if (e.Table is "project" or "tool.poetry" && e.Key is "name" or "version")
            {
                identity[$"[{e.Table}] {e.Key}"] = e.Value;
            }
            else if (e.Table == "project" && e.Key == "dependencies")
            {
                AddRequirements(entries, "project.dependencies", e.Value);
            }
            else if (e.Table == "project.optional-dependencies")
            {
                AddRequirements(entries, $"project.optional-dependencies.{e.Key}", e.Value);
            }
            else if (e.Table == "dependency-groups")
            {
                AddRequirements(entries, $"dependency-groups.{e.Key}", e.Value);
            }
            else if (e.Table is "project.scripts" or "project.gui-scripts" or "tool.poetry.scripts" or "tool.poetry.dependencies" or "tool.poetry.dev-dependencies" ||
                     (e.Table.StartsWith("tool.poetry.group.", StringComparison.Ordinal) && e.Table.EndsWith(".dependencies", StringComparison.Ordinal)))
            {
                entries.Add($"{e.Table}.{e.Key}");
            }
        }
        return new ManifestSnapshot(identity, entries);
    }

    public static ManifestSnapshot? ReadCargo(string text)
    {
        var toml = TomlLineReader.Read(text);
        if (toml is null) return null;

        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in toml)
        {
            if (e.Table == "package" && e.Key is "name" or "version")
            {
                identity[$"[package] {e.Key}"] = e.Value;
                continue;
            }

            var segments = e.Table.Split('.');
            if (CargoDependencyTables.Contains(segments[^1]))
            {
                entries.Add($"{e.Table}.{e.Key.Split('.')[0]}");
            }
            else if (segments.Length >= 2 && CargoDependencyTables.Contains(segments[^2]))
            {
                entries.Add(e.Table); // [dependencies.serde]
            }
        }
        return new ManifestSnapshot(identity, entries);
    }

    public static ManifestSnapshot ReadGoMod(string text)
    {
        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new HashSet<string>(StringComparer.Ordinal);
        bool inRequire = false;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Split("//")[0].Trim();
            if (line.Length == 0) continue;
            if (inRequire)
            {
                if (line == ")") { inRequire = false; continue; }
                entries.Add("require " + line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]);
                continue;
            }
            if (line.StartsWith("module ", StringComparison.Ordinal) || line == "module") identity["module"] = line[6..].Trim();
            else if (line.StartsWith("require (", StringComparison.Ordinal) || line == "require(") inRequire = true;
            else if (line.StartsWith("require ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2) entries.Add("require " + parts[1]);
            }
        }
        return new ManifestSnapshot(identity, entries);
    }

    public static ManifestSnapshot? ReadSetupCfg(string text)
    {
        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string section = string.Empty;
        string? key = null;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';')) continue;
            if (char.IsWhiteSpace(raw[0]) && key is not null)
            {
                AddCfgValue(section, key, trimmed, identity, entries);
                continue;
            }
            if (trimmed.StartsWith('['))
            {
                if (!trimmed.EndsWith(']')) return null;
                section = trimmed[1..^1].Trim();
                key = null;
                continue;
            }
            int sep = trimmed.IndexOfAny(['=', ':']);
            if (sep <= 0) return null;
            key = trimmed[..sep].Trim();
            var value = trimmed[(sep + 1)..].Trim();
            if (section == "metadata" && key is "name" or "version") identity[$"[metadata] {key}"] = value;
            else if (value.Length > 0) AddCfgValue(section, key, value, identity, entries);
        }
        return new ManifestSnapshot(identity, entries);
    }

    private static void AddCfgValue(string section, string key, string value, Dictionary<string, string> identity, HashSet<string> entries)
    {
        if (section == "options" && key == "install_requires" || section == "options.extras_require")
        {
            entries.Add($"{section}.{key}:{TomlLineReader.RequirementName(value)}");
        }
        else if (section == "options.entry_points")
        {
            entries.Add($"{section}.{key}:{value.Split('=')[0].Trim()}");
        }
        else if (section == "metadata" && key is "name" or "version")
        {
            identity[$"[metadata] {key}"] = identity.TryGetValue($"[metadata] {key}", out var v) ? v + " " + value : value;
        }
    }

    private static void AddRequirements(HashSet<string> entries, string prefix, string arrayValue)
    {
        foreach (var requirement in TomlLineReader.ArrayStrings(arrayValue))
        {
            entries.Add($"{prefix}:{TomlLineReader.RequirementName(requirement)}");
        }
    }
}
