using EsCode.Application.Services;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Workspaces;

public sealed class WorkspaceAddressTests : IDisposable
{
    private readonly TwoRootWorkspace _two = new();

    public void Dispose() => _two.Dispose();

    [Theory]
    [InlineData("api:src/a.cs", "api", "src/a.cs")]
    [InlineData("mobil:App.tsx", "mobil", "App.tsx")]
    [InlineData("  api: src/a.cs ", "api", "src/a.cs")]
    [InlineData("api:", "api", "")]
    [InlineData("c:src/a.cs", "c", "src/a.cs")]
    public void TrySplit_ReadsRootPrefix(string address, string root, string path)
    {
        Assert.True(WorkspaceAddress.TrySplit(address, out var actualRoot, out var actualPath));
        Assert.Equal(root, actualRoot);
        Assert.Equal(path, actualPath);
    }

    [Theory]
    [InlineData("src/a.cs")]
    [InlineData("")]
    [InlineData(".")]
    [InlineData(":src/a.cs")]
    [InlineData("src/odd:name.txt")]
    [InlineData(@"C:\proj\api\src\a.cs")]
    [InlineData("C:/proj/api/src/a.cs")]
    [InlineData(@"d:\x")]
    public void TrySplit_NoPrefix(string address)
    {
        Assert.False(WorkspaceAddress.TrySplit(address, out var root, out var path));
        Assert.Equal(string.Empty, root);
        Assert.Equal(address.Trim(), path);
    }

    [Fact]
    public void Resolve_PrefixedAddress_LandsInTheNamedRoot()
    {
        var api = WorkspaceAddress.Resolve(_two.Workspace, "api:src/a.cs");
        Assert.Equal("api", api.Root.Name);
        Assert.Equal("src/a.cs", api.RelativePath);
        Assert.Equal(Path.Combine(_two.ApiPath, "src", "a.cs"), api.FullPath);
        Assert.Equal("api:src/a.cs", api.Address);
        Assert.Equal(_two.Workspace.Id, api.WorkspaceId);

        var mobil = WorkspaceAddress.Resolve(_two.Workspace, "MOBIL:App.tsx");
        Assert.Equal("mobil", mobil.Root.Name);
        Assert.Equal(Path.Combine(_two.MobilPath, "App.tsx"), mobil.FullPath);
    }

    [Fact]
    public void Resolve_RootOnlyAddress_IsTheRootFolder()
    {
        var location = WorkspaceAddress.Resolve(_two.Workspace, "mobil:");
        Assert.Equal(_two.MobilPath, location.FullPath);
        Assert.Equal(string.Empty, location.RelativePath);
    }

    [Fact]
    public void Resolve_UnprefixedPath_WorksWithSingleRoot()
    {
        var single = Workspace.SingleRoot(_two.ApiPath);

        var location = WorkspaceAddress.Resolve(single, "src/a.cs");

        Assert.Equal(Path.Combine(_two.ApiPath, "src", "a.cs"), location.FullPath);
        Assert.Equal("src/a.cs", location.Address);
        Assert.False(location.IsMultiRoot);

        // The prefix stays optional, not forbidden.
        Assert.Equal(location.FullPath, WorkspaceAddress.Resolve(single, "api:src/a.cs").FullPath);
    }

    [Fact]
    public void Resolve_UnprefixedRelativePath_IsAmbiguousWithSeveralRoots()
    {
        var ex = Assert.Throws<ArgumentException>(() => WorkspaceAddress.Resolve(_two.Workspace, "src/a.cs"));
        Assert.Contains("api", ex.Message);
        Assert.Contains("mobil", ex.Message);
    }

    [Theory]
    [InlineData("web:src/a.cs")]
    [InlineData("http://example.com/x")]
    public void Resolve_UnknownRoot_IsRejected(string address)
    {
        var ex = Assert.Throws<ArgumentException>(() => WorkspaceAddress.Resolve(_two.Workspace, address));
        Assert.Contains("Unknown workspace root", ex.Message);

        Assert.Throws<ArgumentException>(() => WorkspaceAddress.Resolve(Workspace.SingleRoot(_two.ApiPath), address));
    }

    [Theory]
    [InlineData("api:../../etc/passwd")]
    [InlineData("api:../mobil/App.tsx")]
    [InlineData("api:src/../../mobil/App.tsx")]
    [InlineData("api:/etc/passwd")]
    [InlineData("mobil:..")]
    public void Resolve_EscapeFromRoot_IsRejected(string address)
    {
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(_two.Workspace, address));
    }

    [Fact]
    public void Resolve_PathOfAnotherProject_IsRejectedForTheNamedRoot()
    {
        var mobilFile = Path.Combine(_two.MobilPath, "App.tsx");

        // The file is inside the workspace, but not inside the root the address names.
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(_two.Workspace, $"api:{mobilFile}"));
    }

    [Fact]
    public void Resolve_AbsolutePath_IsMappedToTheRootThatContainsIt()
    {
        var location = WorkspaceAddress.Resolve(_two.Workspace, Path.Combine(_two.MobilPath, "App.tsx"));
        Assert.Equal("mobil", location.Root.Name);
        Assert.Equal("App.tsx", location.RelativePath);
    }

    [Fact]
    public void Resolve_AbsolutePathOutsideEveryRoot_IsRejected()
    {
        var outside = Path.Combine(_two.BaseDir, "elsewhere", "x.txt");
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(_two.Workspace, outside));
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(_two.Workspace, "/etc/passwd"));
    }

    [Fact]
    public void Resolve_SiblingFolderWithSamePrefix_IsNotInsideTheRoot()
    {
        // ".../api-private" starts with ".../api" as a string but is a different folder.
        var sibling = Path.Combine(_two.BaseDir, "api-private", "secret.txt");
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(_two.Workspace, sibling));
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(_two.Workspace, "api:../api-private/secret.txt"));
    }

    [Theory]
    [InlineData(@"C:\proj\api\src\a.cs")]
    [InlineData("C:/proj/api/src/a.cs")]
    public void Resolve_WindowsDrivePath_IsNotMistakenForARootNamedC(string drivePath)
    {
        var workspace = new Workspace();
        var cRoot = Path.Combine(_two.BaseDir, "C");
        Directory.CreateDirectory(cRoot);
        workspace.AddRoot(cRoot);
        workspace.AddRoot(_two.ApiPath);
        Assert.Equal("C", workspace.Roots[0].Name);

        Assert.True(WorkspaceAddress.IsWindowsDrivePath(drivePath));

        // A drive path is an absolute path. It is outside both roots, so it is refused as such
        // instead of being read as "file proj/api/src/a.cs in root C".
        Assert.Throws<UnauthorizedAccessException>(() => WorkspaceAddress.Resolve(workspace, drivePath));

        // The root named C is still reachable through a real address.
        Assert.Equal(Path.Combine(cRoot, "src", "a.cs"), WorkspaceAddress.Resolve(workspace, "C:src/a.cs").FullPath);
    }

    [Fact]
    public void Resolve_WithoutRoots_ReportsThatNoFolderIsOpen()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => WorkspaceAddress.Resolve(new Workspace(), "a.txt"));
        Assert.Contains("No active workspace", ex.Message);
    }

    [Fact]
    public void RootNames_DefaultToFolderName_AndRepeatsGetNumericSuffix()
    {
        var workspace = new Workspace();
        var first = workspace.AddRoot(Path.Combine(_two.BaseDir, "one", "app"));
        var second = workspace.AddRoot(Path.Combine(_two.BaseDir, "two", "app"));
        var third = workspace.AddRoot(Path.Combine(_two.BaseDir, "three", "App") + Path.DirectorySeparatorChar);
        var custom = workspace.AddRoot(Path.Combine(_two.BaseDir, "four"), "my:api/v2");

        Assert.Equal("app", first.Name);
        Assert.Equal("app-2", second.Name);
        Assert.Equal("App-3", third.Name);
        Assert.Equal("my-api-v2", custom.Name);
        Assert.Equal(4, workspace.Roots.Select(r => r.Id).Distinct().Count());
    }
}
