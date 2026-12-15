using EsCode.Benchmarks.Definitions;

namespace EsCode.Benchmarks.Verification;

/// <summary>
/// Runs the hidden verification of a task. The verification files live in the task folder, outside the
/// agent's workspace; they are copied in only here, after the agent's turn has ended.
/// </summary>
public static class HiddenVerifier
{
    private const int TailLines = 14;
    private const int TailChars = 1400;

    public static async Task<VerificationOutcome> RunAsync(
        BenchmarkTask task,
        Toolchain toolchain,
        string workspace,
        string scratchDirectory,
        CancellationToken ct = default)
    {
        var hidden = Path.Combine(workspace, VerificationSpec.HiddenDirectoryName);
        // Whatever the agent put under this name (a folder, a file, a link) is not part of the verification.
        if (DirectoryCopy.IsLink(hidden) || Directory.Exists(hidden))
        {
            SafeDelete.DeleteTree(hidden);
        }
        else if (File.Exists(hidden))
        {
            File.Delete(hidden);
        }
        DirectoryCopy.Copy(task.VerifyDirectory, hidden);

        var outcome = await ScrubbedProcess.RunAsync(
            toolchain.Command,
            task.Verify.Args,
            workspace,
            scratchDirectory,
            TimeSpan.FromSeconds(Math.Clamp(task.Verify.TimeoutSeconds, 1, 600)),
            ct);

        var output = (outcome.StdOut + "\n" + outcome.StdErr).Trim();
        if (outcome.TimedOut)
        {
            output = $"verification timed out after {task.Verify.TimeoutSeconds}s\n{output}".Trim();
        }
        else if (!outcome.Started)
        {
            output = $"verification could not be started: {output}";
        }

        return new VerificationOutcome(outcome.Succeeded, outcome.TimedOut, outcome.ExitCode, outcome.DurationMs, Tail(output));
    }

    private static string Tail(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        var tail = string.Join('\n', lines.Skip(Math.Max(0, lines.Length - TailLines)));
        return tail.Length <= TailChars ? tail : tail[^TailChars..];
    }
}
