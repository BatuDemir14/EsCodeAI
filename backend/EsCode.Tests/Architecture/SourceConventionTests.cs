using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace EsCode.Tests.Architecture;

/// <summary>File-level conventions for production code: one top-level type per file, no oversized files.</summary>
public sealed partial class SourceConventionTests
{
    private const int MaxLines = 400;

    /// <summary>Files allowed to exceed <see cref="MaxLines"/>; each entry needs an open issue that removes it.</summary>
    private static readonly string[] OversizeAllowList =
    [
        "EsCode.Application/Services/AgentOrchestrator.cs" // issue #5
    ];

    [GeneratedRegex(@"^(?:public|internal) (?:sealed |static |abstract |partial )*(?:class|interface|record|enum|struct) (\w+)", RegexOptions.Multiline)]
    private static partial Regex TopLevelType();

    private static string BackendRoot([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    private static IEnumerable<(string Relative, string Full)> ProductionSources()
    {
        var root = BackendRoot();
        foreach (var project in new[] { "EsCode.Domain", "EsCode.Application", "EsCode.Infrastructure", "EsCode.Api", "EsCode.Benchmarks" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Contains("/bin/") || relative.Contains("/obj/")) continue;
                yield return (relative, file);
            }
        }
    }

    [Fact]
    public void EveryFile_DeclaresAtMostOneTopLevelType_NamedAfterTheFile()
    {
        var offenders = new List<string>();
        foreach (var (relative, full) in ProductionSources())
        {
            var names = TopLevelType().Matches(File.ReadAllText(full)).Select(m => m.Groups[1].Value).Distinct().ToArray();
            if (names.Length > 1)
            {
                offenders.Add($"{relative}: {string.Join(", ", names)}");
            }
            else if (names.Length == 1 && names[0] != Path.GetFileNameWithoutExtension(full))
            {
                offenders.Add($"{relative}: declares {names[0]}");
            }
        }

        Assert.True(offenders.Count == 0, "One type per file, file named after the type:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void NoFile_ExceedsLineLimit()
    {
        var offenders = ProductionSources()
            .Where(f => !OversizeAllowList.Contains(f.Relative))
            .Select(f => (f.Relative, Lines: File.ReadLines(f.Full).Count()))
            .Where(f => f.Lines > MaxLines)
            .Select(f => $"{f.Relative}: {f.Lines} lines")
            .ToArray();

        Assert.True(offenders.Length == 0, $"Files over {MaxLines} lines:\n" + string.Join("\n", offenders));
    }
}
