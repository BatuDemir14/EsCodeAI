using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using EsCode.Application.Interfaces;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Runs Git in the user's repository for background-job worktrees. Unlike the checkpoint store this is the user's
/// repository, so its configuration is respected, with these exceptions: hooks point at an empty folder (no hook of
/// the repository runs for our own operations), file-system monitors, signing and automatic maintenance are off,
/// optional locks are not taken (a status check never rewrites the user's index) and Git never prompts. Inherited
/// <c>GIT_*</c> variables that could redirect Git to another repository are dropped. Arguments are passed as an
/// array, never through a shell, and every call has a time limit after which its process tree is killed.
/// </summary>
public sealed class WorktreeGitRunner
{
    private static readonly HashSet<string> KeptGitVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "GIT_CONFIG_GLOBAL", "GIT_CONFIG_SYSTEM", "GIT_CONFIG_NOSYSTEM", "GIT_EXEC_PATH"
    };

    private readonly WorktreeOptions _options;
    private readonly IAppDataPaths _paths;

    public WorktreeGitRunner(WorktreeOptions options, IAppDataPaths paths)
    {
        _options = options;
        _paths = paths;
    }

    /// <summary>Empty folder used as <c>core.hooksPath</c>; created on first use.</summary>
    public string EmptyHooksDirectory => Path.Combine(_paths.DataRoot, "git-support", "empty-hooks");

    /// <summary>Folder for commit message files (<see cref="CommitMessageFile"/>).</summary>
    public string MessagesDirectory => Path.Combine(_paths.DataRoot, "git-support", "messages");

    public CommitMessageFile Message(string message) => new(MessagesDirectory, message);

    /// <summary>Empty file used as <c>core.attributesFile</c> (no global attributes can assign drivers to our commands).</summary>
    public string EmptyFile => Path.Combine(_paths.DataRoot, "git-support", "empty");

    public Task<WorktreeGitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
        RunAsync(workingDirectory, arguments, null, ct);

    public Task<WorktreeGitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, TimeSpan? timeout, CancellationToken ct = default) =>
        RunAsync(workingDirectory, arguments, timeout, null, null, ct);

    public Task<WorktreeGitResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout,
        IReadOnlyDictionary<string, string>? environment,
        IReadOnlyList<string>? extraConfiguration,
        CancellationToken ct = default) =>
        RunAsync(workingDirectory, arguments, timeout, environment, extraConfiguration, null, ct);

    /// <summary>
    /// Same as the other overloads; <paramref name="environment"/> adds variables (a job's explicit <c>GIT_DIR</c> and
    /// <c>GIT_WORK_TREE</c>) and <paramref name="extraConfiguration"/> adds <c>-c</c> settings after the fixed ones.
    /// </summary>
    /// <exception cref="WorktreeGitException">Git could not be started or ran out of time.</exception>
    public async Task<WorktreeGitResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout,
        IReadOnlyDictionary<string, string>? environment,
        IReadOnlyList<string>? extraConfiguration,
        byte[]? standardInput,
        CancellationToken ct = default)
    {
        PrepareHooksDirectory();

        var psi = new ProcessStartInfo
        {
            FileName = _options.GitExecutable,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        foreach (var key in psi.Environment.Keys
                     .Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase) && !KeptGitVariables.Contains(k))
                     .ToList())
        {
            psi.Environment.Remove(key);
        }
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_MERGE_AUTOEDIT"] = "no";
        psi.Environment["GIT_EDITOR"] = "true";
        psi.Environment["LC_ALL"] = "C";
        foreach (var (key, value) in environment ?? new Dictionary<string, string>()) psi.Environment[key] = value;

        string[] fixedConfiguration =
        [
            $"core.hooksPath={EmptyHooksDirectory}",
            $"core.attributesFile={EmptyFile}",
            "core.fsmonitor=false",
            "diff.external=",
            "core.quotePath=false",
            "i18n.commitEncoding=UTF-8",
            "i18n.logOutputEncoding=UTF-8",
            "commit.gpgsign=false",
            "tag.gpgsign=false",
            "gc.auto=0",
            "maintenance.auto=false",
            "advice.detachedHead=false"
        ];
        foreach (var setting in fixedConfiguration)
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(setting);
        }
        foreach (var setting in extraConfiguration ?? [])
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(setting);
        }
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);

        var command = arguments.Count > 0 ? arguments[0] : string.Empty;
        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            throw new WorktreeGitException($"Git başlatılamadı: {ex.Message}", ex);
        }
        var limit = timeout ?? _options.GitTimeout;
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(limit);
        try
        {
            using var stdout = new MemoryStream();
            var outTask = process.StandardOutput.BaseStream.CopyToAsync(stdout, limited.Token);
            var errTask = process.StandardError.ReadToEndAsync(limited.Token);
            var inTask = WriteInputAsync(process, standardInput, limited.Token);
            await Task.WhenAll(outTask, errTask, inTask);
            await process.WaitForExitAsync(limited.Token);
            return new WorktreeGitResult(process.ExitCode, stdout.ToArray(), await errTask);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            ct.ThrowIfCancellationRequested();
            throw new WorktreeGitException($"git {command} {limit.TotalSeconds:0} saniyede bitmedi.");
        }
    }

    private static async Task WriteInputAsync(Process process, byte[]? input, CancellationToken ct)
    {
        try
        {
            if (input is { Length: > 0 }) await process.StandardInput.BaseStream.WriteAsync(input, ct);
        }
        catch (IOException)
        {
            // Git exited without reading everything; its exit code tells the story.
        }
        finally
        {
            process.StandardInput.Close();
        }
    }

    private void PrepareHooksDirectory()
    {
        var dir = EmptyHooksDirectory;
        Directory.CreateDirectory(dir);
        if (!File.Exists(EmptyFile) || new FileInfo(EmptyFile).Length > 0) File.WriteAllBytes(EmptyFile, []);
        // Nothing may live in it: a file placed there would run as a hook of the user's repository.
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            try
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
                else File.Delete(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new WorktreeGitException($"Boş hook klasörü temizlenemedi: {dir}", ex);
            }
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone.
        }
    }
}
