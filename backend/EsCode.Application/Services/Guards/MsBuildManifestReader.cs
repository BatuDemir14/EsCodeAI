using System.Xml;
using System.Xml.Linq;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// MSBuild project files (<c>*.csproj</c>/<c>*.fsproj</c>/<c>*.vbproj</c>), read with an XML parser and compared
/// fail-closed:
/// <list type="bullet">
/// <item>identity properties count from unconditional top-level <c>PropertyGroup</c>s; the same properties anywhere else
/// (a conditional group, <c>Choose/When</c>, a target) are recorded with where they sit, so adding, changing or
/// removing one is an identity change too;</item>
/// <item>the <c>Sdk</c> attribute, <c>&lt;Sdk&gt;</c> and <c>&lt;Import&gt;</c> elements (with conditions) are identity;</item>
/// <item>dependency items (<c>PackageReference</c>, <c>ProjectReference</c>, <c>PackageVersion</c>, <c>FrameworkReference</c>,
/// <c>Reference</c>) are keyed by Include/Update plus the item's and its group's <c>Condition</c>: changing a condition
/// is a removal of the old entry; any item with <c>Remove="…"</c> is a removal by itself.</item>
/// </list>
/// Null when the text is not well-formed XML.
/// </summary>
internal static class MsBuildManifestReader
{
    private static readonly HashSet<string> IdentityProperties = new(StringComparer.Ordinal)
    {
        "AssemblyName", "RootNamespace", "Version", "VersionPrefix", "VersionSuffix", "PackageId", "AssemblyVersion",
        "FileVersion", "PackageVersion", "Authors", "Company", "Product", "PackageLicenseExpression"
    };

    private static readonly HashSet<string> DependencyItems = new(StringComparer.Ordinal)
    {
        "PackageReference", "ProjectReference", "PackageVersion", "FrameworkReference", "Reference"
    };

    public static ManifestSnapshot? Read(string text)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(text);
        }
        catch (XmlException)
        {
            return null;
        }
        if (doc.Root is null) return null;
        var root = doc.Root;

        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        void AddIdentity(string key, string value) =>
            identity[key] = identity.TryGetValue(key, out var previous) ? previous + " | " + value : value;

        if ((string?)root.Attribute("Sdk") is { } sdk) AddIdentity("Sdk", sdk);
        foreach (var element in root.Descendants())
        {
            var name = element.Name.LocalName;
            if (name is "Import" or "Sdk")
            {
                AddIdentity(name, $"{(string?)element.Attribute("Project") ?? (string?)element.Attribute("Name")} [{(string?)element.Attribute("Condition")}]");
                continue;
            }
            if (!IdentityProperties.Contains(name) || element.Parent?.Name.LocalName != "PropertyGroup") continue;

            var group = element.Parent;
            bool topLevel = group.Parent == root && group.Attribute("Condition") is null && element.Attribute("Condition") is null;
            var key = topLevel ? name : $"{name} [{Where(element)}]";
            AddIdentity(key, element.Value.Trim());
        }

        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int removeItems = 0;
        foreach (var element in root.Descendants().Where(e => e.Parent?.Name.LocalName == "ItemGroup" && DependencyItems.Contains(e.Name.LocalName)))
        {
            var include = (string?)element.Attribute("Include") ?? (string?)element.Attribute("Update");
            if (element.Attribute("Remove") is { } remove)
            {
                // A Remove item is a removal of its own: it can never match an entry of the other version.
                entries.Add($"{element.Name.LocalName} Remove={remove.Value} #{removeItems++}");
                continue;
            }
            if (string.IsNullOrWhiteSpace(include)) continue;
            var condition = $"{(string?)element.Parent!.Attribute("Condition")}|{(string?)element.Attribute("Condition")}";
            entries.Add(condition == "|" ? $"{element.Name.LocalName}:{include}" : $"{element.Name.LocalName}:{include} [Condition {condition}]");
        }
        return new ManifestSnapshot(identity, entries);
    }

    private static string Where(XElement element) =>
        string.Join("/", element.AncestorsAndSelf().Reverse().Skip(1).Select(e =>
            e.Attribute("Condition") is { } c ? $"{e.Name.LocalName}[{c.Value}]" : e.Name.LocalName));
}
