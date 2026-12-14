using System.Text.Json;
using System.Text.Json.Nodes;

namespace EsCode.Application.Services.Guards;

/// <summary><c>package.json</c> and <c>composer.json</c>, read with a real JSON parser; null when the text is not a JSON object.</summary>
internal static class JsonManifestReader
{
    private static readonly string[] PackageJsonIdentity = ["name", "version", "license", "author", "private"];
    private static readonly string[] PackageJsonSections =
        ["dependencies", "devDependencies", "peerDependencies", "optionalDependencies", "scripts", "bundleDependencies", "bundledDependencies"];

    private static readonly string[] ComposerIdentity = ["name", "version", "license", "authors"];
    private static readonly string[] ComposerSections = ["require", "require-dev", "scripts"];

    private static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static ManifestSnapshot? ReadPackageJson(string text) => Read(text, PackageJsonIdentity, PackageJsonSections);

    public static ManifestSnapshot? ReadComposerJson(string text) => Read(text, ComposerIdentity, ComposerSections);

    private static ManifestSnapshot? Read(string text, string[] identityFields, string[] sections)
    {
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(text, documentOptions: Options) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
        if (root is null) return null;

        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in identityFields)
        {
            if (root.TryGetPropertyValue(field, out var value)) identity[field] = value?.ToJsonString() ?? "null";
        }

        var entries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in sections)
        {
            if (!root.TryGetPropertyValue(section, out var node) || node is null) continue;
            if (node is JsonObject obj)
            {
                foreach (var key in obj.Select(p => p.Key)) entries.Add($"{section}.{key}");
            }
            else if (node is JsonArray array)
            {
                foreach (var item in array) entries.Add($"{section}.{item?.ToJsonString().Trim('"')}");
            }
        }
        return new ManifestSnapshot(identity, entries);
    }
}
