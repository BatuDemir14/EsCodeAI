using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// The settings UI's hook editor (see <see cref="IHookConfigEditor"/>). The workspace file is only written inside the
/// real workspace root (a <c>.escode</c> folder or file that links elsewhere is refused) and replaced atomically.
/// </summary>
public sealed class HookConfigEditor : IHookConfigEditor
{
    private readonly IAppDataPaths _paths;
    private readonly object _sync = new();

    public HookConfigEditor(IAppDataPaths paths)
    {
        _paths = paths;
    }

    public HookEditResult Save(string source, string? workspaceRoot, string? replaceKey, HookEntryInput input) =>
        Edit(source, workspaceRoot, (text, realRoot, display) =>
            HookFileEditor.Upsert(text, input, replaceKey, source, realRoot, display));

    public HookEditResult Delete(string source, string? workspaceRoot, string key) =>
        Edit(source, workspaceRoot, (text, realRoot, _) => HookFileEditor.Remove(text, key, source, realRoot));

    private HookEditResult Edit(string source, string? workspaceRoot, Func<string?, string?, string, HookEditResult> change)
    {
        if (!TryLocate(source, workspaceRoot, out var path, out var realRoot, out var display, out var error))
        {
            return HookEditResult.Fail(error!);
        }

        lock (_sync)
        {
            string? current = null;
            if (File.Exists(path))
            {
                if (new FileInfo(path).Length > HookCatalogService.MaxFileBytes)
                {
                    return HookEditResult.Fail($"Hook dosyası {HookCatalogService.MaxFileBytes / 1024} KB sınırını aşıyor.");
                }
                current = File.ReadAllText(path, Encoding.UTF8);
            }

            var result = change(current, realRoot, display);
            if (!result.Ok) return result;
            if (Encoding.UTF8.GetByteCount(result.Text!) > HookCatalogService.MaxFileBytes)
            {
                return HookEditResult.Fail($"Hook dosyası {HookCatalogService.MaxFileBytes / 1024} KB sınırını aşardı.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            File.WriteAllText(temp, result.Text!, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return result;
        }
    }

    private bool TryLocate(string source, string? workspaceRoot, out string path, out string? realRoot, out string display, out string? error)
    {
        path = string.Empty;
        realRoot = null;
        display = HookCatalogService.UserFileName;
        error = null;
        if (source == HookSources.User)
        {
            path = Path.Combine(_paths.EnsureDataRoot(), HookCatalogService.UserFileName);
            return true;
        }
        if (source != HookSources.Workspace)
        {
            error = "Kaynak 'user' ya da 'workspace' olmalı.";
            return false;
        }

        realRoot = string.IsNullOrWhiteSpace(workspaceRoot) ? null : WorkspacePathGuard.ResolveRealPath(workspaceRoot);
        if (realRoot is null || !Directory.Exists(realRoot))
        {
            error = "Çalışma alanı kökü bulunamadı.";
            return false;
        }

        display = HookCatalogService.WorkspaceFile;
        var folder = Path.Combine(realRoot, ".escode");
        path = Path.Combine(folder, "hooks.json");
        foreach (var existing in new[] { folder, path }.Where(p => Directory.Exists(p) || File.Exists(p)))
        {
            var real = WorkspacePathGuard.ResolveRealPath(existing);
            if (real is null || !WorkspacePathGuard.IsInside(realRoot, real) ||
                !real.Equals(Path.GetFullPath(existing), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            {
                error = "Hook dosyası ya da .escode klasörü bir bağlantı (symlink); düzenlenmedi.";
                return false;
            }
        }
        return true;
    }
}
