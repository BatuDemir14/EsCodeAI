namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>
/// Matches an import to the file it names without resolving it at index time (so a file added later is
/// found without re-indexing its importers). The importing side stores a key; the imported file derives the
/// keys it answers to. Keys are root-relative paths without extension; Python module keys carry a
/// <c>py:</c> prefix and are matched by path suffix.
/// </summary>
internal static class ImportPaths
{
    public const string PythonPrefix = "py:";

    private static readonly string[] ScriptExtensions =
        [".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs"];

    /// <summary>Key for a relative JS/TS import (<c>./x</c>, <c>../y/z.js</c>); null for package imports or paths leaving the root.</summary>
    public static string? ScriptImportKey(string importingFile, string specifier)
    {
        if (!specifier.StartsWith("./", StringComparison.Ordinal) &&
            !specifier.StartsWith("../", StringComparison.Ordinal) &&
            specifier is not ("." or ".."))
        {
            return null;
        }

        var joined = Join(DirectoryOf(importingFile), specifier);
        return joined is null ? null : StripExtension(joined, ScriptExtensions);
    }

    /// <summary>Key for a Python import: <c>a.b</c> gives <c>py:a/b</c>; a relative <c>..x</c> resolves against the importing file.</summary>
    public static string? PythonImportKey(string importingFile, string module)
    {
        module = module.Trim();
        if (module.Length == 0) return null;

        int dots = 0;
        while (dots < module.Length && module[dots] == '.') dots++;
        var rest = module[dots..].Replace('.', '/');
        if (dots == 0) return PythonPrefix + rest;

        var directory = DirectoryOf(importingFile);
        for (int i = 1; i < dots; i++)
        {
            if (directory.Length == 0) return null;
            directory = DirectoryOf(directory);
        }

        var path = directory.Length == 0 ? rest : rest.Length == 0 ? directory : directory + "/" + rest;
        return path.Length == 0 ? null : path;
    }

    /// <summary>Every key an import of <paramref name="path"/> could have been stored under.</summary>
    public static IReadOnlyList<string> KeysAnsweredBy(string path)
    {
        var keys = new List<string>();
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var withoutExtension = extension.Length == 0 ? path : path[..^extension.Length];
        var fileName = withoutExtension[(withoutExtension.LastIndexOf('/') + 1)..];
        var directory = DirectoryOf(path);

        if (Array.IndexOf(ScriptExtensions, extension) >= 0)
        {
            keys.Add(withoutExtension);
            if (fileName == "index" && directory.Length > 0) keys.Add(directory);
        }
        else if (extension == ".py")
        {
            var modulePath = fileName == "__init__" ? directory : withoutExtension;
            if (modulePath.Length == 0) return keys;
            keys.Add(modulePath);
            var segments = modulePath.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                keys.Add(PythonPrefix + string.Join('/', segments[i..]));
            }
        }

        return keys;
    }

    /// <summary>
    /// The inverse of <see cref="KeysAnsweredBy"/> for path keys (not <c>py:</c> module keys): the files an
    /// import stored under <paramref name="key"/> could mean, most likely first.
    /// </summary>
    public static IReadOnlyList<string> PathsAnswering(string key)
    {
        var paths = new List<string>(ScriptExtensions.Length * 2 + 2);
        foreach (var extension in ScriptExtensions) paths.Add(key + extension);
        foreach (var extension in ScriptExtensions) paths.Add(key + "/index" + extension);
        paths.Add(key + ".py");
        paths.Add(key + "/__init__.py");
        return paths;
    }

    /// <summary>The extensions a script import may leave out or spell out.</summary>
    public static IReadOnlyList<string> ScriptFileExtensions => ScriptExtensions;

    /// <summary>A script path without its extension: the form path keys are stored in.</summary>
    public static string StripScriptExtension(string path) => StripExtension(path, ScriptExtensions);

    private static string DirectoryOf(string path)
    {
        int cut = path.LastIndexOf('/');
        return cut < 0 ? string.Empty : path[..cut];
    }

    private static string? Join(string directory, string relative)
    {
        var parts = new List<string>(directory.Length == 0 ? [] : directory.Split('/'));
        foreach (var segment in relative.Split('/'))
        {
            if (segment.Length == 0 || segment == ".") continue;
            if (segment == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(segment);
        }

        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    private static string StripExtension(string path, string[] extensions)
    {
        foreach (var extension in extensions)
        {
            if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return path[..^extension.Length];
        }

        return path;
    }
}
