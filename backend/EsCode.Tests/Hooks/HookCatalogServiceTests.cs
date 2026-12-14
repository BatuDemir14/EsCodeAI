using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;
using EsCode.Infrastructure.Hooks;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Tests.Hooks;

/// <summary>
/// Loading the user's and the project's hook files together, and the approval of project hooks: keyed by a
/// fingerprint of the exact content, withdrawn by any change.
/// </summary>
public sealed class HookCatalogServiceTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "EsCodeHookCatalog_" + Guid.NewGuid().ToString("N")[..10]);
    private readonly string _data;
    private readonly string _workspace;

    public HookCatalogServiceTests()
    {
        _data = Path.Combine(_temp, "data");
        _workspace = Path.Combine(_temp, "ws");
        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(_workspace);
    }

    private HookCatalogService Service()
    {
        var paths = new AppDataPaths(_data, isOverridden: true);
        return new HookCatalogService(paths, new JsonHookStateStore(paths));
    }

    private void UserFile(string json) => File.WriteAllText(Path.Combine(_data, "hooks.json"), json);

    private void WorkspaceFile(string json)
    {
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode"));
        File.WriteAllText(Path.Combine(_workspace, ".escode", "hooks.json"), json);
    }

    private const string StopHook = """{ "hooks": { "Stop": [ { "command": "node lint.js" } ] } }""";
    private const string PreHook = """{ "hooks": { "PreToolUse": [ { "matcher": "write_file", "command": "node guard.js" } ] } }""";

    [Fact]
    public void UserAndWorkspaceHooks_AreMerged_EachWithItsSource()
    {
        UserFile(StopHook);
        WorkspaceFile(PreHook);

        var catalog = Service().Load([_workspace]);

        Assert.Equal([HookSources.User, HookSources.Workspace], catalog.Files.Select(f => f.Source));
        Assert.True(catalog.Files[0].Approved);
        Assert.Null(catalog.Files[0].RootPath);
        Assert.False(catalog.Files[1].Approved);
        Assert.Equal("node guard.js", Assert.Single(catalog.Files[1].Hooks).Command);
        Assert.Equal(HookSources.Workspace, catalog.Files[1].Hooks[0].Source);
    }

    [Fact]
    public void NoFiles_GiveAnEmptyCatalog_AndCreateNothing()
    {
        Directory.Delete(_data);

        var catalog = Service().Load([_workspace]);

        Assert.Empty(catalog.Files);
        Assert.False(Directory.Exists(_data));
    }

    [Fact]
    public void ApprovingTheShownFingerprint_ApprovesTheFile_AndSurvivesANewService()
    {
        WorkspaceFile(PreHook);
        var fingerprint = Service().Load([_workspace]).Files.Single().Fingerprint;

        Assert.True(Service().Approve(_workspace, fingerprint));

        Assert.True(Service().Load([_workspace]).Files.Single().Approved);
    }

    [Fact]
    public void AnyChange_WithdrawsTheApproval_EvenWhenChangedBack()
    {
        WorkspaceFile(PreHook);
        var service = Service();
        Assert.True(service.Approve(_workspace, service.Load([_workspace]).Files.Single().Fingerprint));

        WorkspaceFile(PreHook + " ");
        Assert.False(service.Load([_workspace]).Files.Single().Approved);

        WorkspaceFile(PreHook);
        Assert.False(service.Load([_workspace]).Files.Single().Approved);
    }

    [Fact]
    public void ApprovingAStaleFingerprint_IsRefused()
    {
        WorkspaceFile(PreHook);
        var service = Service();
        var shown = service.Load([_workspace]).Files.Single().Fingerprint;
        WorkspaceFile(StopHook); // changed after the dialog was shown

        Assert.False(service.Approve(_workspace, shown));
        Assert.False(service.Approve(_workspace, ""));
        Assert.False(service.Load([_workspace]).Files.Single().Approved);
    }

    [Fact]
    public void Revoke_WithdrawsTheApproval()
    {
        WorkspaceFile(PreHook);
        var service = Service();
        service.Approve(_workspace, service.Load([_workspace]).Files.Single().Fingerprint);

        service.Revoke(_workspace);

        Assert.False(service.Load([_workspace]).Files.Single().Approved);
    }

    [Fact]
    public void TheSameContentInAnotherRoot_IsNotApprovedByTheFirstRootsApproval()
    {
        var other = Path.Combine(_temp, "other");
        Directory.CreateDirectory(Path.Combine(other, ".escode"));
        File.WriteAllText(Path.Combine(other, ".escode", "hooks.json"), PreHook);
        WorkspaceFile(PreHook);
        var service = Service();
        var files = service.Load([_workspace, other]).Files;
        Assert.NotEqual(files[0].Fingerprint, files[1].Fingerprint);

        service.Approve(_workspace, files[0].Fingerprint);

        Assert.Equal([true, false], service.Load([_workspace, other]).Files.Select(f => f.Approved));
    }

    [Fact]
    public void DisablingAHook_IsRemembered()
    {
        UserFile(StopHook);
        var service = Service();
        var hook = service.Load([]).Files.Single().Hooks.Single();

        service.SetEnabled(hook.Key, false);
        Assert.False(Service().Load([]).IsEnabled(hook));

        service.SetEnabled(hook.Key, true);
        Assert.True(Service().Load([]).IsEnabled(hook));
    }

    [Fact]
    public void AHookFileLinkedFromOutsideTheRoot_IsSkipped()
    {
        if (OperatingSystem.IsWindows()) return; // creating links needs extra rights on Windows runners
        var outside = Path.Combine(_temp, "outside.json");
        File.WriteAllText(outside, PreHook);
        Directory.CreateDirectory(Path.Combine(_workspace, ".escode"));
        File.CreateSymbolicLink(Path.Combine(_workspace, ".escode", "hooks.json"), outside);

        var file = Service().Load([_workspace]).Files.Single();

        Assert.Empty(file.Hooks);
        Assert.False(file.Approved);
        Assert.Contains(file.Problems, p => p.Message.Contains("dışına", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOversizedFile_IsSkipped()
    {
        WorkspaceFile(PreHook + new string(' ', HookCatalogService.MaxFileBytes));

        var file = Service().Load([_workspace]).Files.Single();

        Assert.Empty(file.Hooks);
        Assert.Contains(file.Problems, p => p.Message.Contains("KB", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
