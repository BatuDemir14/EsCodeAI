namespace EsCode.Application.Services.CodeIndex;

/// <summary>
/// Puts a file into an architectural layer from its location alone: the root name and the path inside the
/// root. This is a guess based on naming conventions, not on what the code does; results say so.
/// <para>
/// A location is the root name followed by the path segments. The rules are applied in this order and the
/// first hit wins:
/// </para>
/// <list type="number">
/// <item>Tests: the file name, a project name or a directory matches a rule of the <c>tests</c> layer.</item>
/// <item>Project names (<c>*.Api</c>, <c>*.Application</c>, …), segments read left to right.</item>
/// <item>UI directories (<c>desktop</c>, <c>src/features</c>, <c>components</c>, …) anywhere in the location:
/// a front end is one layer whatever its inner folders are called (<c>desktop/src/services/x.ts</c> is UI).</item>
/// <item>The other directory names, the deepest one first (<c>api/src/services/x.ts</c> is application); the
/// root name is the shallowest and so decides only when nothing inside the root does.</item>
/// <item>Nothing matched: <c>other</c>.</item>
/// </list>
/// The rule table is data: pass another list to the constructor to override it.
/// </summary>
public sealed class CodeLayerClassifier
{
    private const string NoRule = "no rule matched";

    private readonly IReadOnlyList<CodeLayerRule> _rules;

    public CodeLayerClassifier(IReadOnlyList<CodeLayerRule>? rules = null)
    {
        _rules = rules ?? DefaultRules;
    }

    // Declared before Default: static members are initialised in order.
    public static IReadOnlyList<CodeLayerRule> DefaultRules { get; } = BuildDefaultRules();

    public static CodeLayerClassifier Default { get; } = new();

    public CodeLayerMatch Classify(string? rootName, string relativePath)
    {
        var segments = new List<string>();
        if (!string.IsNullOrWhiteSpace(rootName)) segments.Add(rootName.Trim());
        segments.AddRange((relativePath ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (segments.Count == 0) return new CodeLayerMatch(CodeLayers.Other, NoRule);

        // The last segment is the file name unless the path is empty (root name only).
        bool hasFile = !string.IsNullOrWhiteSpace(relativePath);
        int directoryCount = hasFile ? segments.Count - 1 : segments.Count;
        var fileName = hasFile ? segments[^1] : string.Empty;

        var tests = _rules.Where(r => r.Layer == CodeLayers.Tests).ToList();
        var ui = _rules.Where(r => r.Layer == CodeLayers.Ui).ToList();
        var others = _rules.Where(r => r.Layer != CodeLayers.Tests).ToList();
        var notUi = others.Where(r => r.Layer != CodeLayers.Ui).ToList();

        return FirstMatch(tests, CodeLayerRuleKind.FileName, segments, directoryCount, fileName)
            ?? FirstMatch(tests, CodeLayerRuleKind.Project, segments, directoryCount, fileName)
            ?? FirstMatch(tests, CodeLayerRuleKind.Directory, segments, directoryCount, fileName)
            ?? FirstMatch(others, CodeLayerRuleKind.Project, segments, directoryCount, fileName)
            ?? FirstMatch(ui, CodeLayerRuleKind.Directory, segments, directoryCount, fileName)
            ?? FirstMatch(notUi, CodeLayerRuleKind.Directory, segments, directoryCount, fileName, deepestFirst: true)
            ?? FirstMatch(others, CodeLayerRuleKind.FileName, segments, directoryCount, fileName)
            ?? new CodeLayerMatch(CodeLayers.Other, NoRule);
    }

    private static CodeLayerMatch? FirstMatch(
        List<CodeLayerRule> rules,
        CodeLayerRuleKind kind,
        List<string> segments,
        int directoryCount,
        string fileName,
        bool deepestFirst = false)
    {
        var ofKind = rules.Where(r => r.Kind == kind).ToList();
        if (ofKind.Count == 0) return null;

        if (kind == CodeLayerRuleKind.FileName)
        {
            if (fileName.Length == 0) return null;
            var rule = ofKind.FirstOrDefault(r => Wildcard(r.Pattern, fileName, StringComparison.Ordinal));
            return rule is null ? null : new CodeLayerMatch(rule.Layer, rule.Describe());
        }

        for (int step = 0; step < directoryCount; step++)
        {
            int i = deepestFirst ? directoryCount - 1 - step : step;
            foreach (var rule in ofKind)
            {
                if (MatchesAt(rule.Pattern, segments, i, directoryCount)) return new CodeLayerMatch(rule.Layer, rule.Describe());
            }
        }

        return null;
    }

    /// <summary>True when the pattern's names equal the directory segments starting at <paramref name="start"/>.</summary>
    private static bool MatchesAt(string pattern, List<string> segments, int start, int directoryCount)
    {
        var parts = pattern.Split('/');
        if (start + parts.Length > directoryCount) return false;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!Wildcard(parts[i], segments[start + i], StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }

    /// <summary>Match where <c>*</c> is any run of characters.</summary>
    private static bool Wildcard(string pattern, string text, StringComparison comparison)
    {
        var parts = pattern.Split('*');
        if (parts.Length == 1) return string.Equals(pattern, text, comparison);

        int position = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 0) continue;
            if (i == 0)
            {
                if (!text.StartsWith(part, comparison)) return false;
                position = part.Length;
            }
            else if (i == parts.Length - 1)
            {
                return text.Length - position >= part.Length && text.EndsWith(part, comparison);
            }
            else
            {
                int found = text.IndexOf(part, position, comparison);
                if (found < 0) return false;
                position = found + part.Length;
            }
        }

        return true;
    }

    private static List<CodeLayerRule> BuildDefaultRules()
    {
        var rules = new List<CodeLayerRule>();
        void Add(string layer, CodeLayerRuleKind kind, params string[] patterns) =>
            rules.AddRange(patterns.Select(p => new CodeLayerRule(layer, kind, p)));

        Add(CodeLayers.Tests, CodeLayerRuleKind.FileName,
            "*.test.*", "*.spec.*", "*Tests.cs", "*Test.cs", "test_*.py", "*_test.py", "*_test.go", "*Test.java", "*Tests.java");
        Add(CodeLayers.Tests, CodeLayerRuleKind.Project, "*.Tests", "*.Test", "*.UnitTests", "*.IntegrationTests", "*.Specs");
        Add(CodeLayers.Tests, CodeLayerRuleKind.Directory, "test", "tests", "__tests__", "spec", "specs", "e2e");

        Add(CodeLayers.Api, CodeLayerRuleKind.Project, "*.Api", "*.WebApi", "*.Web", "*.Host", "*.Server");
        Add(CodeLayers.Application, CodeLayerRuleKind.Project, "*.Application", "*.UseCases");
        Add(CodeLayers.Domain, CodeLayerRuleKind.Project, "*.Domain");
        Add(CodeLayers.Infrastructure, CodeLayerRuleKind.Project, "*.Infrastructure", "*.Persistence", "*.Data");
        Add(CodeLayers.Ui, CodeLayerRuleKind.Project, "*.Desktop", "*.UI", "*.Mobile", "*.Frontend");

        Add(CodeLayers.Ui, CodeLayerRuleKind.Directory,
            "desktop", "ui", "frontend", "front-end", "web", "webapp", "client", "mobile", "mobil",
            "src/features", "components", "pages", "views", "screens", "widgets", "layouts", "hooks");
        Add(CodeLayers.Api, CodeLayerRuleKind.Directory,
            "api", "apis", "controllers", "controller", "routes", "routers", "endpoints", "handlers");
        Add(CodeLayers.Application, CodeLayerRuleKind.Directory,
            "application", "services", "service", "usecases", "use-cases", "use_cases");
        Add(CodeLayers.Domain, CodeLayerRuleKind.Directory, "domain", "models", "model", "entities", "entity");
        Add(CodeLayers.Infrastructure, CodeLayerRuleKind.Directory,
            "infrastructure", "infra", "persistence", "repositories", "repository", "clients", "data", "db",
            "database", "migrations");
        return rules;
    }
}
