using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Adds, replaces and removes single entries of a <c>hooks.json</c> text, keeping every other entry (and unknown keys)
/// as they are. A new entry is validated with <see cref="HookConfigParser"/> under the file's own source, so an
/// edit can never produce a hook the loader would refuse (for example a shell in a project file). Entries are
/// identified by <see cref="HookDefinition.Key"/>, the same key the list shows.
/// </summary>
public static class HookFileEditor
{
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 16
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Adds <paramref name="input"/>, or replaces the entry with <paramref name="replaceKey"/> when one is given.
    /// <paramref name="existingText"/> is the current file (null or blank when it does not exist yet).
    /// </summary>
    public static HookEditResult Upsert(
        string? existingText, HookEntryInput input, string? replaceKey, string source, string? rootPath, string displayFile)
    {
        if (!TryLoad(existingText, out var root, out var hooks, out var loadError)) return HookEditResult.Fail(loadError!);

        var hookEvent = HookEvents.All.FirstOrDefault(e => e.Equals(input.Event?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (hookEvent is null) return HookEditResult.Fail($"Bilinmeyen olay '{input.Event}' (desteklenenler: {string.Join(", ", HookEvents.All)}).");

        var entry = ToJson(input);
        var probe = new JsonObject { ["hooks"] = new JsonObject { [hookEvent] = new JsonArray(entry.DeepClone()) } };
        var (parsed, problems) = HookConfigParser.Parse(probe.ToJsonString(), source, rootPath, displayFile);
        if (problems.Count > 0 || parsed.Count != 1)
        {
            return HookEditResult.Fail(problems.Count > 0 ? problems[0].Message : "Hook doğrulanamadı.");
        }
        var hook = parsed[0];

        int insertAt = -1;
        if (!string.IsNullOrWhiteSpace(replaceKey))
        {
            var found = Find(hooks!, replaceKey, source, rootPath);
            if (found is null) return HookEditResult.Fail("Değiştirilecek hook dosyada bulunamadı; liste yenilenip yeniden deneyin.");
            var (oldEvent, oldArray, oldIndex) = found.Value;
            oldArray.RemoveAt(oldIndex);
            if (oldEvent == hookEvent) insertAt = oldIndex;
        }

        if (!string.Equals(replaceKey, hook.Key, StringComparison.Ordinal) && Find(hooks!, hook.Key, source, rootPath) is not null)
        {
            return HookEditResult.Fail("Aynı hook bu dosyada zaten var.");
        }

        if (hooks![hookEvent] is not JsonArray list)
        {
            list = [];
            hooks[hookEvent] = list;
        }
        if (insertAt >= 0 && insertAt <= list.Count) list.Insert(insertAt, entry);
        else list.Add(entry);

        return new HookEditResult(root!.ToJsonString(WriteOptions) + "\n", null, hook);
    }

    /// <summary>Removes the entry with <paramref name="key"/>; an event left without entries is removed too.</summary>
    public static HookEditResult Remove(string? existingText, string key, string source, string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(existingText)) return HookEditResult.Fail("Hook dosyası bulunamadı.");
        if (!TryLoad(existingText, out var root, out var hooks, out var loadError)) return HookEditResult.Fail(loadError!);
        var found = Find(hooks!, key, source, rootPath);
        if (found is null) return HookEditResult.Fail("Silinecek hook dosyada bulunamadı; liste yenilenip yeniden deneyin.");
        var (hookEvent, array, index) = found.Value;
        array.RemoveAt(index);
        if (array.Count == 0) hooks!.Remove(hookEvent);
        return new HookEditResult(root!.ToJsonString(WriteOptions) + "\n", null);
    }

    private static bool TryLoad(string? text, out JsonObject? root, out JsonObject? hooks, out string? error)
    {
        root = null;
        hooks = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            hooks = [];
            root = new JsonObject { ["hooks"] = hooks };
            return true;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text.TrimStart('﻿'), documentOptions: ReadOptions);
        }
        catch (JsonException)
        {
            error = "Mevcut hooks.json geçerli JSON değil; önce dosyayı düzeltin.";
            return false;
        }

        if (node is not JsonObject obj)
        {
            error = "Mevcut hooks.json bir JSON nesnesi değil; önce dosyayı düzeltin.";
            return false;
        }
        root = obj;
        if (obj["hooks"] is null)
        {
            hooks = [];
            obj["hooks"] = hooks;
            return true;
        }
        if (obj["hooks"] is not JsonObject existing)
        {
            error = "Mevcut hooks.json içindeki \"hooks\" bir nesne değil; önce dosyayı düzeltin.";
            return false;
        }
        hooks = existing;
        return true;
    }

    private static (string Event, JsonArray Array, int Index)? Find(JsonObject hooks, string key, string source, string? rootPath)
    {
        foreach (var (eventName, value) in hooks)
        {
            if (value is not JsonArray array) continue;
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i] is not JsonObject) continue;
                var probe = new JsonObject { ["hooks"] = new JsonObject { [eventName] = new JsonArray(array[i]!.DeepClone()) } };
                var (parsed, _) = HookConfigParser.Parse(probe.ToJsonString(), source, rootPath, "probe");
                if (parsed.Count == 1 && parsed[0].Key.Equals(key, StringComparison.Ordinal)) return (eventName, array, i);
            }
        }
        return null;
    }

    private static JsonObject ToJson(HookEntryInput input)
    {
        var entry = new JsonObject();
        if (!string.IsNullOrWhiteSpace(input.Matcher)) entry["matcher"] = input.Matcher.Trim();
        entry["command"] = input.Command?.Trim() ?? string.Empty;
        if (input.Args is { Count: > 0 } args) entry["args"] = new JsonArray([.. args.Select(a => (JsonNode?)JsonValue.Create(a))]);
        if (input.Shell) entry["shell"] = true;
        if (!string.IsNullOrWhiteSpace(input.Cwd)) entry["cwd"] = input.Cwd.Trim();
        if (input.Env is { Count: > 0 } env)
        {
            var envObject = new JsonObject();
            foreach (var (name, value) in env) envObject[name] = value;
            entry["env"] = envObject;
        }
        if (input.TimeoutSeconds is { } timeout) entry["timeoutSeconds"] = timeout;
        return entry;
    }
}
