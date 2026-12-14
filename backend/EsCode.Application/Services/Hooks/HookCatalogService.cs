using System.Security.Cryptography;
using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Reads <c>&lt;data dir&gt;/hooks.json</c> (the user's own hooks, trusted) and <c>.escode/hooks.json</c> in each
/// workspace root (project content, untrusted). A project file is only read from inside its real root (a link that
/// leaves it is skipped), is size-capped, and is approved as a whole: the approval stores a SHA-256 fingerprint of
/// the root path and the raw bytes, and the moment the file differs (or is gone) that approval is deleted, so even
/// changing it back needs a new approval. Files are read on every call, so edits take effect at once.
/// </summary>
public sealed class HookCatalogService : IHookCatalogService
{
    public const int MaxFileBytes = 64 * 1024;
    public const string UserFileName = "hooks.json";
    public const string WorkspaceFile = ".escode/hooks.json";

    private readonly IAppDataPaths _paths;
    private readonly IHookStateStore _state;
    private readonly object _approvalSync = new();

    public HookCatalogService(IAppDataPaths paths, IHookStateStore state)
    {
        _paths = paths;
        _state = state;
    }

    public HookCatalog Load(IReadOnlyList<string> workspaceRoots)
    {
        var files = new List<HookFileStatus>();
        var userPath = Path.Combine(_paths.DataRoot, UserFileName);
        if (File.Exists(userPath))
        {
            files.Add(ReadFile(HookSources.User, null, userPath, UserFileName, approved: _ => true));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in workspaceRoots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            var realRoot = WorkspacePathGuard.ResolveRealPath(root);
            if (realRoot is null || !Directory.Exists(realRoot) || !seen.Add(realRoot)) continue;
            if (ReadWorkspaceFile(realRoot) is { } status) files.Add(status);
        }

        return new HookCatalog(files, _state.GetDisabledKeys());
    }

    public bool Approve(string workspaceRoot, string fingerprint)
    {
        var realRoot = WorkspacePathGuard.ResolveRealPath(workspaceRoot);
        if (realRoot is null || string.IsNullOrEmpty(fingerprint)) return false;
        lock (_approvalSync)
        {
            var current = ReadWorkspaceFile(realRoot);
            if (current is null || !current.Fingerprint.Equals(fingerprint, StringComparison.Ordinal)) return false;
            _state.SetApproval(realRoot, fingerprint);
            return true;
        }
    }

    public void Revoke(string workspaceRoot)
    {
        var realRoot = WorkspacePathGuard.ResolveRealPath(workspaceRoot) ?? workspaceRoot;
        _state.RemoveApproval(realRoot);
    }

    public void SetEnabled(string hookKey, bool enabled) => _state.SetDisabled(hookKey, !enabled);

    private HookFileStatus? ReadWorkspaceFile(string realRoot)
    {
        var path = Path.Combine(realRoot, ".escode", "hooks.json");
        if (!File.Exists(path))
        {
            // Gone counts as changed: a file that comes back needs a new approval.
            if (_state.GetApproval(realRoot) is not null) _state.RemoveApproval(realRoot);
            return null;
        }

        return ReadFile(HookSources.Workspace, realRoot, path, WorkspaceFile, fingerprint =>
        {
            var stored = _state.GetApproval(realRoot);
            if (stored is null) return false;
            if (stored.Equals(fingerprint, StringComparison.Ordinal)) return true;
            _state.RemoveApproval(realRoot);
            return false;
        });
    }

    private static HookFileStatus ReadFile(string source, string? realRoot, string path, string display, Func<string, bool> approved)
    {
        var realPath = WorkspacePathGuard.ResolveRealPath(path);
        if (realPath is null || (realRoot is not null && !WorkspacePathGuard.IsInside(realRoot, realPath)))
        {
            return Failed("Dosya çalışma alanının dışına işaret ediyor; atlandı.");
        }

        byte[] bytes;
        try
        {
            using var stream = new FileStream(realPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[MaxFileBytes + 1];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (read > MaxFileBytes) return Failed($"Dosya {MaxFileBytes / 1024} KB sınırını aşıyor; atlandı.");
            bytes = buffer[..read];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed("Dosya okunamadı.");
        }

        var fingerprint = Fingerprint(realRoot, bytes);
        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return new HookFileStatus(source, realRoot, path, fingerprint, false, [],
                [new HookProblem(source, display, "Dosya metin değil; atlandı.")]);
        }

        var text = new UTF8Encoding(false).GetString(bytes);
        var (hooks, problems) = HookConfigParser.Parse(text, source, realRoot, display);
        return new HookFileStatus(source, realRoot, path, fingerprint, approved(fingerprint), hooks, problems);

        HookFileStatus Failed(string message) =>
            new(source, realRoot, path, string.Empty, false, [], [new HookProblem(source, display, message)]);
    }

    private static string Fingerprint(string? realRoot, byte[] bytes)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes((realRoot ?? "user") + "\n"));
        sha.AppendData(bytes);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }
}
