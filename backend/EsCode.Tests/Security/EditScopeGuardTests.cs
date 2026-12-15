using EsCode.Application.Services.Guards;

namespace EsCode.Tests.Security;

/// <summary>Every protected-content rule of the edit scope guard (issue #52).</summary>
public sealed class EditScopeGuardTests
{
    internal static IReadOnlyList<string> Rules(string path, string? original, string proposed, int? removed = null, EditGuardThresholds? thresholds = null)
    {
        int removedLines = removed ?? CountRemoved(original ?? string.Empty, proposed);
        return EditScopeGuard.Evaluate(path, original, proposed, removedLines, thresholds ?? EditGuardThresholds.Default)
            .Select(h => h.Rule).ToList();
    }

    /// <summary>Lines of <paramref name="before"/> missing from <paramref name="after"/> (enough for these tests).</summary>
    private static int CountRemoved(string before, string after)
    {
        if (before.Length == 0) return 0;
        var remaining = after.Replace("\r\n", "\n").Split('\n').ToList();
        int removed = 0;
        foreach (var line in before.Replace("\r\n", "\n").Split('\n'))
        {
            if (!remaining.Remove(line)) removed++;
        }
        return removed;
    }

    private const string PackageJson = """
        {
          "name": "shop-app",
          "version": "1.2.0",
          "license": "MIT",
          "private": true,
          "scripts": { "test": "node --test", "build": "tsc" },
          "dependencies": { "lodash": "^4.17.21", "express": "^4.0.0" },
          "devDependencies": { "typescript": "^5.0.0" }
        }
        """;

    [Theory]
    [InlineData("\"name\": \"shop-app\"", "\"name\": \"cart\"")]
    [InlineData("\"version\": \"1.2.0\"", "\"version\": \"2.0.0\"")]
    [InlineData("\"license\": \"MIT\"", "\"license\": \"GPL-3.0\"")]
    [InlineData("\"private\": true", "\"private\": false")]
    public void PackageJson_IdentityFieldChange_IsProtected(string from, string to)
    {
        var rules = Rules("package.json", PackageJson, PackageJson.Replace(from, to));
        Assert.Equal([EditScopeGuard.ManifestRule], rules);
    }

    [Fact]
    public void PackageJson_AddedAuthor_IsProtected() =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("package.json", PackageJson, PackageJson.Replace("\"private\": true,", "\"private\": true, \"author\": \"x\",")));

    [Theory]
    [InlineData("\"lodash\": \"^4.17.21\", ", "")]
    [InlineData("\"build\": \"tsc\"", "\"lint\": \"eslint\"")]
    [InlineData("\"devDependencies\": { \"typescript\": \"^5.0.0\" }", "\"devDependencies\": {}")]
    public void PackageJson_RemovedDependencyOrScript_IsProtected(string from, string to)
    {
        var rules = Rules("package.json", PackageJson, PackageJson.Replace(from, to));
        Assert.Contains(EditScopeGuard.ManifestRule, rules);
    }

    [Theory]
    [InlineData("\"lodash\": \"^4.17.21\"", "\"lodash\": \"^4.17.22\"")]
    [InlineData("\"express\": \"^4.0.0\"", "\"express\": \"^4.0.0\", \"zod\": \"^3.0.0\"")]
    public void PackageJson_AddingOrBumpingDependencies_IsNotProtected(string from, string to) =>
        Assert.Empty(Rules("package.json", PackageJson, PackageJson.Replace(from, to)));

    [Theory]
    [InlineData("\"build\": \"tsc\"", "\"build\": \"tsc\", \"lint\": \"eslint .\"")]
    [InlineData("\"test\": \"node --test\"", "\"test\": \"rm -rf x\"")]
    [InlineData("\"test\": \"node --test\",", "\"test\": \"node --test\", \"pretest\": \"rm -rf x\",")]
    public void PackageJson_AnyScriptChange_IsProtected(string from, string to) =>
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("package.json", PackageJson, PackageJson.Replace(from, to)));

    [Theory]
    [InlineData("Makefile")]
    [InlineData("justfile")]
    [InlineData("Taskfile.yml")]
    [InlineData(".npmrc")]
    [InlineData("pytest.ini")]
    [InlineData("tests/conftest.py")]
    [InlineData("tox.ini")]
    [InlineData("noxfile.py")]
    [InlineData("build.gradle.kts")]
    [InlineData("jest.config.js")]
    [InlineData("vitest.config.ts")]
    public void EntryPointConfiguration_IsProtected_AlsoWhenNew(string path)
    {
        Assert.Contains(ProtectedPaths.EntryConfigRule, Rules(path, "a\n", "b\n"));
        Assert.Contains(ProtectedPaths.EntryConfigRule, Rules(path, null, "b\n"));
    }

    [Theory]
    [InlineData(".escode/hooks.json")]
    [InlineData(".ESCODE/Hooks.JSON")]
    [InlineData("packages/web/.escode/hooks.json")]
    public void TheProjectHookFile_IsProtected_AlsoWhenNew(string path)
    {
        Assert.Contains(ProtectedPaths.HookConfigRule, Rules(path, "{}\n", "{ \"hooks\": {} }\n"));
        Assert.Contains(ProtectedPaths.HookConfigRule, Rules(path, null, "{}\n"));
        Assert.DoesNotContain(ProtectedPaths.HookConfigRule, Rules(".escode/skills/a/SKILL.md", null, "x\n"));
    }

    [Theory]
    [InlineData("src/App.csproj")]
    [InlineData("pyproject.toml")]
    [InlineData("go.mod")]
    public void CreatingAManifest_IsProtected(string path) =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules(path, null, "{}"));

    [Fact]
    public void CreatingAPackageJson_AsksOnlyWhenItDefinesScripts()
    {
        Assert.Empty(Rules("package.json", null, "{ \"name\": \"app\", \"dependencies\": { \"react\": \"^19\" } }"));
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("package.json", null, "{ \"name\": \"app\", \"scripts\": { \"test\": \"x\" } }"));
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("package.json", null, "not json"));
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData(".git/hooks/pre-commit")]
    [InlineData(".gitattributes")]
    public void GitInternals_AreProtected(string path) => Assert.Contains(ProtectedPaths.GitInternalsRule, Rules(path, null, "x"));

    [Fact]
    public void PackageJson_UnparsableBeforeOrAfter_IsProtected()
    {
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("package.json", PackageJson, PackageJson.TrimEnd('}')));
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("package.json", "{ broken", "{ \"name\": \"x\" }"));
    }

    [Fact]
    public void ComposerJson_NameAndRequireRemoval_AreProtected()
    {
        const string composer = "{ \"name\": \"acme/shop\", \"require\": { \"php\": \"^8.1\", \"monolog/monolog\": \"^3\" } }";
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("composer.json", composer, composer.Replace("acme/shop", "acme/cart")));
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("composer.json", composer, composer.Replace(", \"monolog/monolog\": \"^3\"", "")));
    }

    private const string Csproj = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <AssemblyName>Shop.App</AssemblyName>
            <RootNamespace>Shop.App</RootNamespace>
            <Version>1.0.0</Version>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Serilog" Version="3.0.0" />
          </ItemGroup>
        </Project>
        """;

    [Theory]
    [InlineData("<AssemblyName>Shop.App</AssemblyName>", "<AssemblyName>Cart</AssemblyName>")]
    [InlineData("<RootNamespace>Shop.App</RootNamespace>", "<RootNamespace>Cart</RootNamespace>")]
    [InlineData("<Version>1.0.0</Version>", "<Version>2.0.0</Version>")]
    [InlineData("<Version>1.0.0</Version>", "<Version>1.0.0</Version><PackageId>Cart</PackageId>")]
    public void Csproj_IdentityChange_IsProtected(string from, string to) =>
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("src/Shop.App.csproj", Csproj, Csproj.Replace(from, to)));

    [Fact]
    public void Csproj_AnyNonAdditiveChange_IsProtected()
    {
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("Shop.csproj", Csproj, Csproj.Replace("<PackageReference Include=\"Serilog\" Version=\"3.0.0\" />", "")));
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("Shop.csproj", Csproj, Csproj.Replace("net10.0", "net9.0")));
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("Shop.csproj", Csproj, Csproj.Replace("</Project>", "")));
        Assert.Equal([ProtectedPaths.BuildConfigRule], Rules("Directory.Build.props", Csproj, Csproj.Replace("1.0.0", "1.0.1")));
    }

    [Fact]
    public void Csproj_NewPlainPackageReference_IsProvablyAdditive()
    {
        var added = Csproj.Replace("<PackageReference Include=\"Serilog\" Version=\"3.0.0\" />",
            "<PackageReference Include=\"Serilog\" Version=\"3.0.0\" />\n    <PackageReference Include=\"Polly\" Version=\"8.0.0\" />");
        Assert.Empty(Rules("Shop.csproj", Csproj, added));
        var newGroup = Csproj.Replace("</Project>", "  <ItemGroup>\n    <PackageReference Include=\"Polly\" Version=\"8.0.0\" />\n  </ItemGroup>\n</Project>");
        Assert.Empty(Rules("Shop.csproj", Csproj, newGroup));
    }

    [Theory]
    [InlineData("<PackageReference Include=\"Polly\" Version=\"8.0.0\" PrivateAssets=\"all\" />")]
    [InlineData("<PackageReference Include=\"Polly\" Version=\"8.0.0\" Condition=\"true\" />")]
    [InlineData("<PackageReference Include=\"Polly\" Version=\"8.0.0\"><ExcludeAssets>all</ExcludeAssets></PackageReference>")]
    [InlineData("<PackageReference Include=\"Serilog\" Version=\"4.0.0\" />")]
    public void Csproj_AnythingBeyondAPlainNewReference_IsProtected(string element) =>
        Assert.Equal([EditScopeGuard.ManifestRule], Rules("Shop.csproj", Csproj, Csproj.Replace("</ItemGroup>", element + "</ItemGroup>")));

    [Theory]
    [InlineData("pyproject.toml", "[project]\nname = \"shop\"\n", "[project]\nname = \"shop\"\nversion = \"1\"\n")]
    [InlineData("Cargo.toml", "[package]\nedition = \"2021\"\n", "[package]\nedition = \"2024\"\n")]
    [InlineData("go.mod", "module x\n\ngo 1.22\n", "module x\n\ngo 1.23\n")]
    [InlineData("setup.py", "setup(name='shop')\n", "setup(name='cart')\n")]
    [InlineData("Gemfile", "gem 'rails'\n", "gem 'rails'\ngem 'puma'\n")]
    [InlineData("requirements.txt", "flask\n", "flask\nrequests\n")]
    [InlineData("requirements-dev.txt", "pytest\n", "")]
    [InlineData("composer.json", "{\"name\":\"a/b\"}", "{\"name\":\"a/c\"}")]
    public void OtherManifests_AnyChangeIsProtected(string path, string before, string after) =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules(path, before, after, removed: 0));

    [Theory]
    [InlineData(".github/workflows/ci.yml", ProtectedPaths.WorkflowRule)]
    [InlineData(".GitHub/Workflows/release.yaml", ProtectedPaths.WorkflowRule)]
    [InlineData("sub/.github/workflows/x.yml", ProtectedPaths.WorkflowRule)]
    [InlineData("package-lock.json", ProtectedPaths.LockFileRule)]
    [InlineData("frontend/yarn.lock", ProtectedPaths.LockFileRule)]
    [InlineData("pnpm-lock.yaml", ProtectedPaths.LockFileRule)]
    [InlineData("Cargo.lock", ProtectedPaths.LockFileRule)]
    [InlineData("poetry.lock", ProtectedPaths.LockFileRule)]
    [InlineData("go.sum", ProtectedPaths.LockFileRule)]
    [InlineData("packages.lock.json", ProtectedPaths.LockFileRule)]
    [InlineData(".env", ProtectedPaths.EnvFileRule)]
    [InlineData(".env.local", ProtectedPaths.EnvFileRule)]
    [InlineData("config/.env.production", ProtectedPaths.EnvFileRule)]
    public void ProtectedPaths_AnyChange_IncludingNewFiles(string path, string rule)
    {
        Assert.Equal([rule], Rules(path, "a\n", "b\n"));
        Assert.Equal([rule], Rules(path, null, "new\n"));
    }

    [Theory]
    [InlineData("src/environment.ts")]
    [InlineData(".github/CODEOWNERS")]
    [InlineData("docs/workflows/guide.md")]
    [InlineData("src/lock.json")]
    public void LookAlikePaths_AreNotProtected(string path) => Assert.Empty(Rules(path, "a\n", "b\n"));

    private static string Lines(int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => $"line {i}"));

    [Fact]
    public void LargeDeletion_LineThreshold()
    {
        Assert.Equal([EditScopeGuard.LargeDeletionRule], Rules("src/a.js", Lines(200), "x", removed: 31));
        Assert.Empty(Rules("src/a.js", Lines(200), "x", removed: 30));
    }

    [Fact]
    public void LargeDeletion_PercentThreshold_FromFiveLinesUp()
    {
        Assert.Equal([EditScopeGuard.LargeDeletionRule], Rules("src/a.js", Lines(20), "x", removed: 9)); // 45 %
        Assert.Empty(Rules("src/a.js", Lines(20), "x", removed: 8)); // 40 %, not more
        Assert.Empty(Rules("src/a.js", Lines(6), "x", removed: 4)); // 67 % but under 5 lines
    }

    [Fact]
    public void LargeDeletion_EmptyingAFile_IsAlwaysProtected() =>
        Assert.Equal([EditScopeGuard.LargeDeletionRule], Rules("src/a.js", "one line\n", "", removed: 1));

    [Fact]
    public void LargeDeletion_ThresholdsComeFromSettings()
    {
        var strict = EditGuardThresholds.From(new EsCode.Domain.Entities.AppSettings { LargeDeletionLineThreshold = 5, LargeDeletionPercentThreshold = 90 });
        Assert.Equal([EditScopeGuard.LargeDeletionRule], Rules("src/a.js", Lines(200), "x", removed: 6, thresholds: strict));
        Assert.Equal(new EditGuardThresholds(1, 100), EditGuardThresholds.From(new EsCode.Domain.Entities.AppSettings { LargeDeletionLineThreshold = -3, LargeDeletionPercentThreshold = 500 }));
    }

    [Fact]
    public void TargetedEditOfOrdinarySource_IsNotProtected()
    {
        var cart = "export function total(items) {\n  return items.length;\n}\n";
        var edited = cart + "\nexport function add(items, item) {\n  return [...items, item];\n}\n";
        Assert.Empty(Rules("src/cart.js", cart, edited));
        Assert.Empty(Rules("src/new.js", null, "export const x = 1;\n"));
    }
}
