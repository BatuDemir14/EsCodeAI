using EsCode.Application.Services.Guards;

namespace EsCode.Tests.Security;

/// <summary>Regression tests for the security review of the edit scope guard (issue #52): fail closed on every trick.</summary>
public sealed class EditScopeGuardBypassTests
{
    private static IReadOnlyList<string> Rules(string path, string? original, string proposed, int removed = 0) =>
        EditScopeGuardTests.Rules(path, original, proposed, removed);

    private const string Cargo = "[package]\nname = \"shop\"\nversion = \"0.1.0\"\n\n[dependencies]\nrand = \"0.8\"\n";

    [Theory]
    // multi-line strings and escapes: the line reader refuses them
    [InlineData("[package]\nname = \"shop\"\ndescription = \"\"\"\n[package]\nname = \"fake\"\n\"\"\"\n")]
    [InlineData("[package]\nname = \"shop\"\ndescription = '''x'''\n")]
    [InlineData("[package]\nname = \"sh\\\"op\"\n")]
    // a dotted key or inline table that sets [package] fields from elsewhere
    [InlineData("package.name = \"cart\"\n[dependencies]\nrand = \"0.8\"\n")]
    [InlineData("package = { name = \"cart\", version = \"0.1.0\" }\n")]
    // duplicate keys and unbalanced brackets
    [InlineData("[package]\nname = \"shop\"\nname = \"cart\"\n")]
    [InlineData("[package\nname = \"shop\"\n")]
    [InlineData("[package]\nname = \"shop\"\nkeywords = [\"a\", \"b\"]]\n")]
    public void Toml_TricksAreProtected(string proposed)
    {
        Assert.NotEmpty(Rules("Cargo.toml", Cargo, proposed));
        Assert.NotEmpty(Rules("pyproject.toml", Cargo.Replace("[package]", "[project]"), proposed.Replace("[package]", "[project]").Replace("package", "project")));
    }

    [Fact]
    public void Toml_DottedVersionKeyChange_IsProtected() =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("Cargo.toml", Cargo, Cargo.Replace("version = \"0.1.0\"", "version.workspace = true")));

    private const string Csproj = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <AssemblyName>Shop</AssemblyName>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Serilog" Version="3.0.0" />
          </ItemGroup>
        </Project>
        """;

    [Theory]
    [InlineData("[package]\nname = \"shop\"\n", "[package]\nname = \"shop\"\npackage . name = \"cart\"\n")]
    [InlineData("[package]\nname = \"shop\"\n", "[package]\nname = \"shop\"\n[ package ]\n")]
    public void Toml_DottedKeysWithWhitespace_AreProtected(string before, string after) =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("Cargo.toml", before, after));

    [Theory]
    [InlineData("<ItemGroup>", "<ItemGroup><PackageReference Remove=\"Serilog\" />")]
    [InlineData("<ItemGroup>", "<ItemGroup><PackageReference Update=\"Serilog\" ExcludeAssets=\"all\" />")]
    [InlineData("<PackageReference Include=\"Serilog\" Version=\"3.0.0\" />", "<PackageReference Include=\"Serilog\" Version=\"3.0.0\" PrivateAssets=\"all\" />")]
    [InlineData("</Project>", "<Target Name=\"X\"><ItemGroup><PackageReference Remove=\"Serilog\" /></ItemGroup></Target></Project>")]
    [InlineData("</Project>", "<Choose><When Condition=\"true\"><ItemGroup><PackageReference Include=\"Evil\" Version=\"1\" /></ItemGroup></When></Choose></Project>")]
    [InlineData("<ItemGroup>", "<ItemGroup Condition=\"'$(Configuration)' == 'Never'\">")]
    [InlineData("<PackageReference Include=\"Serilog\"", "<PackageReference Condition=\"false\" Include=\"Serilog\"")]
    public void MsBuild_DependencyRemovalByRemoveOrCondition_IsProtected(string from, string to) =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("Shop.csproj", Csproj, Csproj.Replace(from, to)));

    [Theory]
    [InlineData("</PropertyGroup>", "</PropertyGroup><PropertyGroup Condition=\"'$(X)' == ''\"><AssemblyName>Cart</AssemblyName></PropertyGroup>")]
    [InlineData("<AssemblyName>Shop</AssemblyName>", "<AssemblyName Condition=\"true\">Cart</AssemblyName><AssemblyName>Shop</AssemblyName>")]
    [InlineData("</Project>", "<Import Project=\"evil.targets\" /></Project>")]
    [InlineData("Sdk=\"Microsoft.NET.Sdk\"", "Sdk=\"Microsoft.NET.Sdk.Web\"")]
    [InlineData("</Project>", "<Choose><When Condition=\"true\"><PropertyGroup><RootNamespace>X</RootNamespace></PropertyGroup></When></Choose></Project>")]
    public void MsBuild_IdentityOutsideTopLevelGroups_ImportsAndSdk_AreProtected(string from, string to) =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("Shop.csproj", Csproj, Csproj.Replace(from, to)));

    [Theory]
    [InlineData("Directory.Build.props")]
    [InlineData("Directory.Build.targets")]
    [InlineData("Directory.Packages.props")]
    [InlineData("build/common.props")]
    [InlineData("build/extra.targets")]
    public void MsBuild_SharedConfiguration_AnyChangeIsProtected(string path) =>
        Assert.Contains(ProtectedPaths.BuildConfigRule, Rules(path, "<Project></Project>", "<Project><!-- x --></Project>"));

    [Theory]
    [InlineData(".github./workflows/ci.yml", ProtectedPaths.PathUnsureRule)]
    [InlineData(".github /workflows/ci.yml", ProtectedPaths.PathUnsureRule)]
    [InlineData(".\\.github\\..\\.github\\workflows\\ci.yml", ProtectedPaths.WorkflowRule)]
    [InlineData("src/../.github/workflows/ci.yml", ProtectedPaths.WorkflowRule)]
    [InlineData(".GITHUB/WORKFLOWS/CI.YML", ProtectedPaths.WorkflowRule)]
    [InlineData(".gіthub/workflows/ci.yml", ProtectedPaths.WorkflowRule)] // Cyrillic і
    [InlineData(".github/w​orkflows/ci.yml", ProtectedPaths.WorkflowRule)] // zero-width space
    [InlineData("GITHUB~1/workflows/ci.yml", ProtectedPaths.PathUnsureRule)]
    [InlineData("../outside/package.json", ProtectedPaths.PathUnsureRule)]
    [InlineData(".еnv", ProtectedPaths.EnvFileRule)] // Cyrillic е
    [InlineData(".env.", ProtectedPaths.PathUnsureRule)]
    [InlineData("package-lock.json ", ProtectedPaths.PathUnsureRule)]
    [InlineData("src/app.js:hidden", ProtectedPaths.PathUnsureRule)]
    [InlineData(".env::$DATA", ProtectedPaths.PathUnsureRule)]
    [InlineData("src/CON", ProtectedPaths.PathUnsureRule)]
    [InlineData("nul.txt", ProtectedPaths.PathUnsureRule)]
    [InlineData("COM1.json", ProtectedPaths.PathUnsureRule)]
    [InlineData("\\\\?\\C:\\ws\\.env", ProtectedPaths.PathUnsureRule)]
    [InlineData("\\\\.\\C:\\ws\\x.js", ProtectedPaths.PathUnsureRule)]
    [InlineData("YARN.LOCK", ProtectedPaths.LockFileRule)]
    public void Paths_AreMatchedInCanonicalForm(string path, string rule)
    {
        Assert.Contains(rule, Rules(path, "a\n", "b\n"));
        Assert.Contains(rule, Rules(path, null, "b\n"));
    }

    [Fact]
    public void Manifests_AreRecognisedInCanonicalForm() =>
        Assert.Contains(EditScopeGuard.ManifestRule, Rules("PACKAGE.JSON.", "{\"name\":\"a\"}", "{\"name\":\"b\"}"));

    [Theory]
    [InlineData("src/ürün.js")]
    [InlineData("docs/çalışma.md")]
    public void TurkishFileNames_StayUnprotected(string path) => Assert.Empty(Rules(path, "a\n", "b\n"));
}
