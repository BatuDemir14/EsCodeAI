using EsCode.Infrastructure.LanguageServers;

namespace EsCode.Tests.LanguageServers;

/// <summary>URIs servers send back (Windows and POSIX forms) and their mapping to workspace-relative paths.</summary>
public sealed class LspPathMappingTests
{
    [Theory]
    [InlineData("file:///c%3A/src/app/a.ts", @"c:\src\app\a.ts")]
    [InlineData("file:///C:/src/app/a%20b.ts", @"C:\src\app\a b.ts")]
    [InlineData("file://server/share/x.cs", @"\\server\share\x.cs")]
    [InlineData("untitled:Untitled-1", null)]
    public void WindowsUris_MapToWindowsPaths(string uri, string? expected)
    {
        Assert.Equal(expected, LspUris.ToPath(uri, isWindows: true));
    }

    [Theory]
    [InlineData("file:///home/u/src/a%20b.ts", "/home/u/src/a b.ts")]
    [InlineData("file://localhost/home/u/a.ts", "/home/u/a.ts")]
    [InlineData("file://otherhost/home/u/a.ts", null)]
    [InlineData("https://example.com/a.ts", null)]
    [InlineData(null, null)]
    public void PosixUris_MapToPosixPaths(string? uri, string? expected)
    {
        Assert.Equal(expected, LspUris.ToPath(uri, isWindows: false));
    }

    [Fact]
    public void FromPath_RoundTrips_OnThisPlatform()
    {
        var path = Path.Combine(Path.GetTempPath(), "esc ode", "ş.ts");
        var uri = LspUris.FromPath(path);

        Assert.StartsWith("file:///", uri);
        Assert.Equal(Path.GetFullPath(path), LspUris.ToPath(uri, OperatingSystem.IsWindows()));
    }

    [Fact]
    public void RelativePaths_InsideTheRoot_UseForwardSlashes_AndOutsideAreNull()
    {
        var root = Path.Combine(Path.GetTempPath(), "escode-root-" + Guid.NewGuid().ToString("N")[..6]);

        Assert.Equal("src/a.ts", RootRelativePaths.Relative(root, Path.Combine(root, "src", "a.ts")));
        Assert.Null(RootRelativePaths.Relative(root, root));
        Assert.Null(RootRelativePaths.Relative(root, root + "-sibling" + Path.DirectorySeparatorChar + "a.ts"));
        Assert.Null(RootRelativePaths.Relative(root, Path.Combine(root, "..", "outside.ts")));
    }

    [Fact]
    public void ARootReachedThroughASymlink_MatchesTheResolvedPath()
    {
        var temp = Path.Combine(Path.GetTempPath(), "escode-link-" + Guid.NewGuid().ToString("N")[..6]);
        var real = Directory.CreateDirectory(Path.Combine(temp, "real")).FullName;
        var link = Path.Combine(temp, "link");
        try
        {
            try
            {
                Directory.CreateSymbolicLink(link, real);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return; // symbolic links need extra rights on some Windows machines
            }
            File.WriteAllText(Path.Combine(real, "a.ts"), string.Empty);

            Assert.Equal("a.ts", RootRelativePaths.Relative(link, Path.Combine(real, "a.ts")));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
