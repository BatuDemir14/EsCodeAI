using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Proves that a manifest change is purely additive in a narrow, allowed way (issue #52); any doubt answers false
/// (the change is then asked about).
/// <list type="bullet">
/// <item><c>package.json</c> (real JSON parser, both sides): new keys under <c>dependencies</c>/<c>devDependencies</c>, or a
/// changed version string of an existing dependency; after undoing exactly those, the documents must be equal. Any
/// change to <c>scripts</c> is NOT additive (scripts are what <c>npm test</c> runs).</item>
/// <item>MSBuild project files (real XML parser, both sides): new <c>&lt;PackageReference Include="…" Version="…" /&gt;</c> elements
/// with exactly those two attributes, no children and no condition, in an unconditional top-level <c>ItemGroup</c>;
/// after removing them, the documents must be equal.</item>
/// </list>
/// </summary>
internal static class AdditiveManifestChange
{
    private static readonly string[] DependencySections = ["dependencies", "devDependencies"];

    public static bool IsAdditivePackageJson(string original, string proposed)
    {
        if (Parse(original) is not JsonObject before || Parse(proposed) is not JsonObject after) return false;

        // scripts are never additive: they decide what "npm test"/"npm run build" execute.
        foreach (var section in DependencySections)
        {
            if (after[section] is null) continue;
            if (after[section] is not JsonObject added) return false;
            var existing = before[section] as JsonObject;
            if (before[section] is not null && existing is null) return false;

            foreach (var key in added.Select(p => p.Key).ToList())
            {
                if (existing is null || !existing.ContainsKey(key))
                {
                    if (added[key] is not JsonValue v || !v.TryGetValue<string>(out _)) return false;
                    added.Remove(key);
                }
                else if (added[key] is JsonValue nv && nv.TryGetValue<string>(out _) &&
                         existing[key] is JsonValue ov && ov.TryGetValue<string>(out var oldVersion))
                {
                    added[key] = oldVersion; // a version bump is allowed
                }
            }
            if (existing is null && added.Count == 0) after.Remove(section);
        }
        return JsonNode.DeepEquals(before, after);
    }

    /// <summary>A new <c>package.json</c> that defines nothing that runs: a JSON object without <c>scripts</c>.</summary>
    public static bool IsInertNewPackageJson(string proposed) =>
        Parse(proposed) is JsonObject root && !root.ContainsKey("scripts");

    public static bool IsAdditiveProjectFile(string original, string proposed)
    {
        XDocument before, after;
        try
        {
            before = XDocument.Parse(original);
            after = XDocument.Parse(proposed);
        }
        catch (XmlException)
        {
            return false;
        }
        if (before.Root is null || after.Root is null) return false;

        var existing = before.Root.Descendants().Where(e => e.Name.LocalName == "PackageReference")
            .Select(e => ((string?)e.Attribute("Include") ?? string.Empty).ToLowerInvariant()).ToHashSet();
        var addable = after.Root.Elements().Where(g => g.Name.LocalName == "ItemGroup" && !g.HasAttributes)
            .SelectMany(g => g.Elements())
            .Where(e => e.Name.LocalName == "PackageReference" && !e.HasElements && string.IsNullOrWhiteSpace(e.Value) &&
                        e.Attributes().Select(a => a.Name.LocalName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(["Include", "Version"]) &&
                        !existing.Contains(((string?)e.Attribute("Include") ?? string.Empty).ToLowerInvariant()))
            .ToList();
        if (addable.Count == 0) return false;
        foreach (var element in addable) element.Remove();
        RemoveEmptyGroups(before);
        RemoveEmptyGroups(after);
        return XNode.DeepEquals(before.Root, after.Root);
    }

    private static void RemoveEmptyGroups(XDocument doc)
    {
        foreach (var group in doc.Root!.Elements().Where(g => g.Name.LocalName == "ItemGroup" && !g.HasAttributes && !g.Nodes().Any()).ToList())
        {
            group.Remove();
        }
    }

    private static JsonNode? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
