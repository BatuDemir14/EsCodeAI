using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>One indexed root taking part in a graph query: its place in the workspace and an open read connection.</summary>
internal sealed class GraphRoot : IDisposable
{
    private const long MaxManifestBytes = 1024 * 1024;

    private readonly SqliteConnection _connection;
    private bool _packageRead;
    private string? _packageName;
    private string? _packageEntry;

    public GraphRoot(int index, string name, string realPath, SqliteConnection connection)
    {
        Index = index;
        Name = name;
        RealPath = realPath;
        _connection = connection;
        Reader = new CodeGraphReader(connection);
    }

    /// <summary>Position among the workspace roots; decides the order of otherwise equal results.</summary>
    public int Index { get; }

    public string Name { get; }

    public string RealPath { get; }

    public CodeGraphReader Reader { get; }

    /// <summary>The <c>name</c> of the root's <c>package.json</c>; null when there is none.</summary>
    public string? PackageName
    {
        get
        {
            ReadPackage();
            return _packageName;
        }
    }

    /// <summary>The entry file the manifest names (<c>types</c>, <c>module</c> or <c>main</c>), root-relative; null when none.</summary>
    public string? PackageEntry
    {
        get
        {
            ReadPackage();
            return _packageEntry;
        }
    }

    public void Dispose() => _connection.Dispose();

    private void ReadPackage()
    {
        if (_packageRead) return;
        _packageRead = true;
        try
        {
            var manifest = new FileInfo(Path.Combine(RealPath, "package.json"));
            if (!manifest.Exists || manifest.Length > MaxManifestBytes) return;

            var json = JsonElement.Parse(File.ReadAllText(manifest.FullName));
            if (json.ValueKind != JsonValueKind.Object) return;
            _packageName = Text(json, "name");
            _packageEntry = Text(json, "types") ?? Text(json, "module") ?? Text(json, "main");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // No readable manifest: package imports of this root are simply not resolved.
        }
    }

    private static string? Text(JsonElement json, string property) =>
        json.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;
}
