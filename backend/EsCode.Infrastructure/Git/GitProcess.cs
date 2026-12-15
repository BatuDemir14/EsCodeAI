using System.Diagnostics;

namespace EsCode.Infrastructure.Git;

/// <summary>Starts git through <see cref="SafeGitInvocation"/> and collects its exit code and output.</summary>
internal static class GitProcess
{
    public static Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string workingDir,
        string arguments,
        CancellationToken ct,
        GitInvocationKind kind = GitInvocationKind.Hardened)
    {
        var (psi, refusal) = SafeGitInvocation.Create(workingDir, arguments, kind);
        return psi is null ? Task.FromResult((128, string.Empty, refusal ?? "git was not run")) : RunAsync(psi, null, ct);
    }

    /// <summary>
    /// Runs git with one process argument per item (no quoting). <paramref name="literalPathspecs"/>: paths are plain
    /// file names. <paramref name="standardInput"/> is written to git's stdin (e.g. for <c>--pathspec-from-file=-</c>).
    /// </summary>
    public static Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string workingDir,
        IReadOnlyList<string> arguments,
        GitInvocationKind kind,
        CancellationToken ct,
        bool literalPathspecs = false,
        string? standardInput = null)
    {
        var (psi, refusal) = SafeGitInvocation.Create(workingDir, arguments, kind, literalPathspecs);
        return psi is null ? Task.FromResult((128, string.Empty, refusal ?? "git was not run")) : RunAsync(psi, standardInput, ct);
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(ProcessStartInfo psi, string? standardInput, CancellationToken ct)
    {
        psi.RedirectStandardInput = standardInput is not null;
        using var proc = new Process { StartInfo = psi };
        proc.Start();
        var stdOutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = proc.StandardError.ReadToEndAsync(ct);
        if (standardInput is not null)
        {
            // UTF-8 without a byte order mark: git reads the path list byte for byte.
            var bytes = new System.Text.UTF8Encoding(false).GetBytes(standardInput);
            await proc.StandardInput.BaseStream.WriteAsync(bytes, ct);
            await proc.StandardInput.BaseStream.FlushAsync(ct);
            proc.StandardInput.Close();
        }
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await stdOutTask, await stdErrTask);
    }
}
