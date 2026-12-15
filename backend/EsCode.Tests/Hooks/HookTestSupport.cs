using System.Text.Json;
using System.Text.Json.Nodes;

namespace EsCode.Tests.Hooks;

/// <summary>
/// Small Node.js helper scripts for hook tests: Node is on every CI runner (Windows, Linux, macOS), so the same
/// script works everywhere and no PowerShell or POSIX-only command is needed. Every hook in these tests is run as
/// <c>node &lt;script&gt; args…</c> (argument array, no shell).
/// </summary>
public static class HookTestSupport
{
    /// <summary>
    /// Appends one JSON line per run to argv[2]: stdin (parsed), environment, working directory and arguments.
    /// Writes argv[5] to stdout and argv[4] to stderr, then exits with argv[3].
    /// </summary>
    public const string RecorderScript = """
        const fs = require('fs');
        const [out, code, errMsg, outMsg] = process.argv.slice(2);
        let s = '';
        process.stdin.setEncoding('utf8');
        process.stdin.on('data', d => s += d);
        process.stdin.on('end', () => {
          fs.appendFileSync(out, JSON.stringify({ stdin: s ? JSON.parse(s) : null, env: process.env, cwd: process.cwd(), argv: process.argv.slice(2) }) + '\n');
          if (outMsg) process.stdout.write(outMsg);
          if (errMsg) process.stderr.write(errMsg);
          process.exitCode = Number(code || 0);
        });
        """;

    /// <summary>Starts a grandchild that never exits, writes "pid childPid" to argv[2], then never exits itself.</summary>
    public const string SleeperScript = """
        const { spawn } = require('child_process');
        const fs = require('fs');
        const child = spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
        fs.writeFileSync(process.argv[2] + '.tmp', process.pid + ' ' + child.pid);
        fs.renameSync(process.argv[2] + '.tmp', process.argv[2]);
        setInterval(() => {}, 1000);
        """;

    public static string WriteScript(string directory, string name, string body)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, body);
        return path;
    }

    /// <summary>One hook entry that runs <c>node script args…</c>.</summary>
    public static JsonObject NodeHook(string script, IEnumerable<string> args, string? matcher = null, int? timeoutSeconds = null)
    {
        var entry = new JsonObject
        {
            ["command"] = "node",
            ["args"] = new JsonArray(new[] { script }.Concat(args).Select(a => (JsonNode)JsonValue.Create(a)!).ToArray())
        };
        if (matcher is not null) entry["matcher"] = matcher;
        if (timeoutSeconds is not null) entry["timeoutSeconds"] = timeoutSeconds;
        return entry;
    }

    /// <summary>The text of a <c>hooks.json</c> with the given entries per event.</summary>
    public static string HooksFile(params (string Event, JsonObject Hook)[] hooks)
    {
        var byEvent = new JsonObject();
        foreach (var group in hooks.GroupBy(h => h.Event))
        {
            byEvent[group.Key] = new JsonArray(group.Select(h => (JsonNode)h.Hook.DeepClone()).ToArray());
        }
        return new JsonObject { ["hooks"] = byEvent }.ToJsonString();
    }

    /// <summary>The runs a recorder hook wrote to <paramref name="outFile"/>; empty when it never ran.</summary>
    public static List<JsonElement> ReadRuns(string outFile) =>
        File.Exists(outFile)
            ? File.ReadAllLines(outFile).Where(l => l.Length > 0).Select(l => JsonElement.Parse(l)).ToList()
            : [];

    /// <summary>Polls until <paramref name="condition"/> holds or the time is up (no fixed sleeps).</summary>
    public static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    public static bool ProcessIsGone(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
