using System.Xml;
using System.Xml.Linq;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// <c>*.csproj</c>/<c>*.fsproj</c>/<c>*.vbproj</c>, <c>Directory.Build.props</c> and other MSBuild files, read with an
/// XML parser: identity properties (any <c>PropertyGroup</c>) and package/project references by Include.
/// Null when the text is not well-formed XML.
/// </summary>
internal static class MsBuildManifestReader
{
    private static readonly HashSet<string> IdentityProperties = new(StringComparer.Ordinal)
    {
        "AssemblyName", "RootNamespace", "Version", "VersionPrefix", "VersionSuffix", "PackageId", "AssemblyVersion",
        "FileVersion", "PackageVersion", "Authors", "Company", "Product", "PackageLicenseExpression"
    };

    private static readonly HashSet<string> RemovableItems = new(StringComparer.Ordinal)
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

        var identity = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in doc.Root.Descendants().Where(e => e.Parent?.Name.LocalName == "PropertyGroup"))
        {
            var name = element.Name.LocalName;
            if (!IdentityProperties.Contains(name)) continue;
            identity[name] = identity.TryGetValue(name, out var previous) ? previous + " | " + element.Value.Trim() : element.Value.Trim();
        }

        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in doc.Root.Descendants().Where(e => e.Parent?.Name.LocalName == "ItemGroup"))
        {
            var name = element.Name.LocalName;
            var include = (string?)element.Attribute("Include") ?? (string?)element.Attribute("Update");
            if (RemovableItems.Contains(name) && !string.IsNullOrWhiteSpace(include)) entries.Add($"{name}:{include}");
        }
        return new ManifestSnapshot(identity, entries);
    }
}
