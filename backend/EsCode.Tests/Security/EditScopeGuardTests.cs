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
        Assert.Equal([EditScopeGuard.IdentityRule], rules);
    }

    [Fact]
    public void PackageJson_AddedAuthor_IsProtected() =>
        Assert.Contains(EditScopeGuard.IdentityRule, Rules("package.json", PackageJson, PackageJson.Replace("\"private\": true,", "\"private\": true, \"author\": \"x\",")));

    [Theory]
    [InlineData("\"lodash\": \"^4.17.21\", ", "")]
    [InlineData("\"build\": \"tsc\"", "\"lint\": \"eslint\"")]
    [InlineData("\"devDependencies\": { \"typescript\": \"^5.0.0\" }", "\"devDependencies\": {}")]
    public void PackageJson_RemovedDependencyOrScript_IsProtected(string from, string to)
    {
        var rules = Rules("package.json", PackageJson, PackageJson.Replace(from, to));
        Assert.Contains(EditScopeGuard.RemovalRule, rules);
    }

    [Theory]
    [InlineData("\"lodash\": \"^4.17.21\"", "\"lodash\": \"^4.17.22\"")]
    [InlineData("\"express\": \"^4.0.0\"", "\"express\": \"^4.0.0\", \"zod\": \"^3.0.0\"")]
    [InlineData("\"build\": \"tsc\"", "\"build\": \"tsc\", \"lint\": \"eslint .\"")]
    public void PackageJson_AddingOrBumpingDependencies_IsNotProtected(string from, string to) =>
        Assert.Empty(Rules("package.json", PackageJson, PackageJson.Replace(from, to)));

    [Fact]
    public void PackageJson_UnparsableBeforeOrAfter_IsProtected()
    {
        Assert.Equal([EditScopeGuard.UnparsableRule], Rules("package.json", PackageJson, PackageJson.TrimEnd('}')));
        Assert.Equal([EditScopeGuard.UnparsableRule], Rules("package.json", "{ broken", "{ \"name\": \"x\" }"));
    }

    [Fact]
    public void ComposerJson_NameAndRequireRemoval_AreProtected()
    {
        const string composer = "{ \"name\": \"acme/shop\", \"require\": { \"php\": \"^8.1\", \"monolog/monolog\": \"^3\" } }";
        Assert.Contains(EditScopeGuard.IdentityRule, Rules("composer.json", composer, composer.Replace("acme/shop", "acme/cart")));
        Assert.Contains(EditScopeGuard.RemovalRule, Rules("composer.json", composer, composer.Replace(", \"monolog/monolog\": \"^3\"", "")));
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
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("src/Shop.App.csproj", Csproj, Csproj.Replace(from, to)));

    [Fact]
    public void Csproj_PackageReferenceRemoval_UnrelatedChange_AndBrokenXml()
    {
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("Shop.csproj", Csproj, Csproj.Replace("<PackageReference Include=\"Serilog\" Version=\"3.0.0\" />", "")));
        Assert.Empty(Rules("Shop.csproj", Csproj, Csproj.Replace("net10.0", "net9.0")));
        Assert.Equal([EditScopeGuard.UnparsableRule], Rules("Shop.csproj", Csproj, Csproj.Replace("</Project>", "")));
        Assert.Equal([ProtectedPaths.BuildConfigRule, EditScopeGuard.IdentityRule], Rules("Directory.Build.props", Csproj, Csproj.Replace("1.0.0", "1.0.1")));
    }

    private const string PyProject = """
        [project]
        name = "shop"
        version = "0.1.0"
        dependencies = [
          "requests>=2.0",
          "click",
        ]

        [project.scripts]
        shop = "shop.cli:main"

        [tool.black]
        line-length = 100 # comment
        """;

    [Fact]
    public void PyProject_Rules()
    {
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("pyproject.toml", PyProject, PyProject.Replace("name = \"shop\"", "name = \"cart\"")));
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("pyproject.toml", PyProject, PyProject.Replace("0.1.0", "0.2.0")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("pyproject.toml", PyProject, PyProject.Replace("  \"click\",\n", "")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("pyproject.toml", PyProject, PyProject.Replace("shop = \"shop.cli:main\"", "")));
        Assert.Empty(Rules("pyproject.toml", PyProject, PyProject.Replace("line-length = 100", "line-length = 120")));
        Assert.Empty(Rules("pyproject.toml", PyProject, PyProject.Replace("\"click\",", "\"click\",\n  \"rich\",")));
        Assert.Equal([EditScopeGuard.UnparsableRule], Rules("pyproject.toml", PyProject, PyProject + "\nthis is not toml\n"));
    }

    private const string Cargo = """
        [package]
        name = "shop"
        version = "0.1.0"
        edition = "2021"

        [dependencies]
        serde = { version = "1", features = ["derive"] }
        rand = "0.8"

        [dependencies.tokio]
        version = "1"
        """;

    [Fact]
    public void Cargo_Rules()
    {
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("Cargo.toml", Cargo, Cargo.Replace("name = \"shop\"", "name = \"cart\"")));
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("Cargo.toml", Cargo, Cargo.Replace("version = \"0.1.0\"", "version = \"1.0.0\"")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("Cargo.toml", Cargo, Cargo.Replace("rand = \"0.8\"\n", "")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("Cargo.toml", Cargo, Cargo.Replace("[dependencies.tokio]\nversion = \"1\"", "")));
        Assert.Empty(Rules("Cargo.toml", Cargo, Cargo.Replace("edition = \"2021\"", "edition = \"2024\"")));
    }

    private const string GoMod = "module example.com/shop\n\ngo 1.22\n\nrequire (\n\tgithub.com/a/b v1.0.0\n\tgithub.com/c/d v2.0.0 // indirect\n)\n\nrequire github.com/e/f v0.1.0\n";

    [Fact]
    public void GoMod_Rules()
    {
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("go.mod", GoMod, GoMod.Replace("example.com/shop", "example.com/cart")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("go.mod", GoMod, GoMod.Replace("\tgithub.com/a/b v1.0.0\n", "")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("go.mod", GoMod, GoMod.Replace("require github.com/e/f v0.1.0\n", "")));
        Assert.Empty(Rules("go.mod", GoMod, GoMod.Replace("go 1.22", "go 1.23")));
    }

    private const string SetupCfg = "[metadata]\nname = shop\nversion = 1.0\n\n[options]\ninstall_requires =\n    requests>=2\n    click\n\n[options.entry_points]\nconsole_scripts =\n    shop = shop.cli:main\n";

    [Fact]
    public void SetupCfg_Rules()
    {
        Assert.Equal([EditScopeGuard.IdentityRule], Rules("setup.cfg", SetupCfg, SetupCfg.Replace("name = shop", "name = cart")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("setup.cfg", SetupCfg, SetupCfg.Replace("    click\n", "")));
        Assert.Equal([EditScopeGuard.RemovalRule], Rules("setup.cfg", SetupCfg, SetupCfg.Replace("    shop = shop.cli:main\n", "")));
        Assert.Equal([EditScopeGuard.UnparsableRule], Rules("setup.cfg", SetupCfg, "garbage line\n" + SetupCfg));
    }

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
