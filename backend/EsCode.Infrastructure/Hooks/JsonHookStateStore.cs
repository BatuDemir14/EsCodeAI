using System.Text.Json;
using EsCode.Application.Interfaces;

namespace EsCode.Infrastructure.Hooks;

/// <summary>
/// Keeps hook approvals and disabled hooks in <c>&lt;data dir&gt;/hooks-state.json</c>. Read once, written through
/// atomically (temporary file, then replace). Reading never creates the data directory. A damaged file is treated
/// as empty, which only ever means "nothing approved".
/// </summary>
public sealed class JsonHookStateStore : IHookStateStore
{
    public const string FileName = "hooks-state.json";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly IAppDataPaths _paths;
    private readonly object _sync = new();
    private StateFile? _state;

    public JsonHookStateStore(IAppDataPaths paths) => _paths = paths;

    public string? GetApproval(string rootPath)
    {
        lock (_sync) return State.Approvals.TryGetValue(rootPath, out var fp) ? fp : null;
    }

    public void SetApproval(string rootPath, string fingerprint)
    {
        lock (_sync)
        {
            State.Approvals[rootPath] = fingerprint;
            Save();
        }
    }

    public void RemoveApproval(string rootPath)
    {
        lock (_sync)
        {
            if (State.Approvals.Remove(rootPath)) Save();
        }
    }

    public IReadOnlySet<string> GetDisabledKeys()
    {
        lock (_sync) return new HashSet<string>(State.Disabled, StringComparer.Ordinal);
    }

    public void SetDisabled(string hookKey, bool disabled)
    {
        lock (_sync)
        {
            bool changed = disabled ? !State.Disabled.Contains(hookKey) : State.Disabled.Contains(hookKey);
            if (!changed) return;
            if (disabled) State.Disabled.Add(hookKey);
            else State.Disabled.Remove(hookKey);
            Save();
        }
    }

    private string FilePath => Path.Combine(_paths.DataRoot, FileName);

    private StateFile State => _state ??= Load();

    private StateFile Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<StateFile>(File.ReadAllText(FilePath));
                if (loaded is not null)
                {
                    return new StateFile
                    {
                        Approvals = new Dictionary<string, string>(loaded.Approvals ?? new(), StringComparer.Ordinal),
                        Disabled = loaded.Disabled ?? []
                    };
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Treated as empty: nothing approved, nothing disabled.
        }
        return new StateFile();
    }

    private void Save()
    {
        var directory = _paths.EnsureDataRoot();
        var target = Path.Combine(directory, FileName);
        var temp = target + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(State, WriteOptions));
        File.Move(temp, target, overwrite: true);
    }

    private sealed class StateFile
    {
        public Dictionary<string, string> Approvals { get; set; } = new(StringComparer.Ordinal);
        public List<string> Disabled { get; set; } = [];
    }
}
