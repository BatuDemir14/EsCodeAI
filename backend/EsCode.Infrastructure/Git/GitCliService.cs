using System.Diagnostics;
using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Git;

public sealed class GitCliService : IGitService
{
    private readonly IWorkspaceService _workspaceService;

    public GitCliService(IWorkspaceService workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public async Task<GitStatusSummary> GetStatusAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var summary = new GitStatusSummary();
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            return summary;
        }

        var check = await RunGitAsync(workspaceRoot, "rev-parse --is-inside-work-tree", ct);
        if (check.ExitCode != 0 || !check.StdOut.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            summary.IsGitRepo = false;
            return summary;
        }

        summary.IsGitRepo = true;
        var statusRes = await RunGitAsync(workspaceRoot, "status --porcelain=v1 -b", ct);
        if (statusRes.ExitCode == 0)
        {
            var lines = statusRes.StdOut.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (line.StartsWith("## "))
                {
                    var header = line[3..];
                    summary.CurrentBranch = GitBranchHeader.BranchName(header);
                    summary.Ahead = GitBranchHeader.Count(header, "ahead");
                    summary.Behind = GitBranchHeader.Count(header, "behind");
                }
                else if (line.Length >= 4)
                {
                    var idxStatus = line[0].ToString();
                    var wtStatus = line[1].ToString();
                    var path = line[3..].Trim().Trim('"');
                    summary.Changes.Add(new GitChangedFile
                    {
                        RelativePath = path.Replace('\\', '/'),
                        IndexStatus = idxStatus,
                        WorkTreeStatus = wtStatus
                    });
                }
            }
        }

        var branchRes = await RunGitAsync(workspaceRoot, "branch --format=%(refname:short)", ct);
        if (branchRes.ExitCode == 0)
        {
            summary.Branches = branchRes.StdOut
                .Replace("\r\n", "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }

        var logRes = await RunGitAsync(workspaceRoot, "log -n 12 --pretty=format:\"%h|%an|%cr|%s\"", ct);
        if (logRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(logRes.StdOut))
        {
            foreach (var l in logRes.StdOut.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = l.Split('|', 4);
                if (parts.Length == 4)
                {
                    summary.RecentCommits.Add(new GitCommitSummary
                    {
                        Hash = parts[0],
                        Author = parts[1],
                        RelativeDate = parts[2],
                        Message = parts[3]
                    });
                }
            }
        }

        return summary;
    }

    public async Task<string> GetDiffAsync(string workspaceRoot, string? relativePath = null, bool staged = false, CancellationToken ct = default)
    {
        var stageFlag = staged ? "--cached " : string.Empty;
        var fileArg = string.IsNullOrWhiteSpace(relativePath) ? string.Empty : $"-- \"{relativePath}\"";
        var res = await RunGitAsync(workspaceRoot, $"diff {stageFlag}{fileArg}", ct);
        return res.StdOut;
    }

    public async Task StageAsync(string workspaceRoot, string relativePath, CancellationToken ct = default)
    {
        _workspaceService.ValidateAndResolvePath(workspaceRoot, relativePath);
        await RunGitAsync(workspaceRoot, $"add -- \"{relativePath}\"", ct);
    }

    public async Task StageAllAsync(string workspaceRoot, CancellationToken ct = default)
    {
        await RunGitAsync(workspaceRoot, "add -A", ct);
    }

    public async Task UnstageAsync(string workspaceRoot, string relativePath, CancellationToken ct = default)
    {
        _workspaceService.ValidateAndResolvePath(workspaceRoot, relativePath);
        await RunGitAsync(workspaceRoot, $"restore --staged -- \"{relativePath}\"", ct);
    }

    public async Task DiscardChangesAsync(string workspaceRoot, string relativePath, CancellationToken ct = default)
    {
        var full = _workspaceService.ValidateAndResolvePath(workspaceRoot, relativePath);
        var res = await RunGitAsync(workspaceRoot, $"checkout -- \"{relativePath}\"", ct);
        if (res.ExitCode != 0 && File.Exists(full))
        {
            await RunGitAsync(workspaceRoot, $"clean -f -- \"{relativePath}\"", ct);
        }
    }

    public async Task<(bool Success, string Output)> CommitAsync(string workspaceRoot, string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return (false, "Commit message cannot be empty.");
        }

        var escaped = message.Replace("\"", "\\\"");
        var res = await RunGitAsync(workspaceRoot, $"commit -m \"{escaped}\"", ct);
        var combined = (res.StdOut + "\n" + res.StdErr).Trim();
        return (res.ExitCode == 0, combined);
    }

    public async Task<(bool Success, string Output)> CheckoutBranchAsync(string workspaceRoot, string branchName, bool createNew, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            return (false, "Branch name required.");
        }

        var flag = createNew ? "-b " : string.Empty;
        var res = await RunGitAsync(workspaceRoot, $"checkout {flag}\"{branchName.Trim()}\"", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> PushAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await RunGitAsync(workspaceRoot, "push", ct);
        if (res.ExitCode != 0 &&
            (res.StdErr.Contains("no upstream branch", StringComparison.OrdinalIgnoreCase) ||
             res.StdErr.Contains("set-upstream", StringComparison.OrdinalIgnoreCase)))
        {
            res = await RunGitAsync(workspaceRoot, "push -u origin HEAD", ct);
        }
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> PullAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await RunGitAsync(workspaceRoot, "pull", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> FetchAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await RunGitAsync(workspaceRoot, "fetch --all --prune", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<string> GetRemoteUrlAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await RunGitAsync(workspaceRoot, "remote get-url origin", ct);
        return res.ExitCode == 0 ? res.StdOut.Trim() : string.Empty;
    }

    public async Task<(bool Success, string Output)> SetRemoteAsync(string workspaceRoot, string remoteUrl, CancellationToken ct = default)
    {
        var clean = (remoteUrl ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clean))
            return (false, "Remote URL is required.");

        var existing = await GetRemoteUrlAsync(workspaceRoot, ct);
        var args = string.IsNullOrWhiteSpace(existing)
            ? $"remote add origin \"{clean}\""
            : $"remote set-url origin \"{clean}\"";
        var res = await RunGitAsync(workspaceRoot, args, ct);
        return (res.ExitCode == 0, res.ExitCode == 0 ? $"Remote origin set to {clean}" : (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> StashAsync(string workspaceRoot, string? message = null, CancellationToken ct = default)
    {
        var args = string.IsNullOrWhiteSpace(message)
            ? "stash push -u"
            : $"stash push -u -m \"{message.Trim().Replace("\"", "\\\"")}\"";
        var res = await RunGitAsync(workspaceRoot, args, ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> StashPopAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await RunGitAsync(workspaceRoot, "stash pop", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> InitRepoAsync(string workspaceRoot, CancellationToken ct = default)
    {
        var res = await RunGitAsync(workspaceRoot, "init", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> CreateWorktreeAsync(
        string workspaceRoot,
        string worktreePath,
        string branchName,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(worktreePath) || string.IsNullOrWhiteSpace(branchName))
            return (false, "Worktree path and branch name are required.");

        var res = await RunGitAsync(workspaceRoot, $"worktree add -b \"{branchName.Trim()}\" \"{worktreePath.Trim()}\"", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    public async Task<(bool Success, string Output)> RemoveWorktreeAsync(
        string workspaceRoot,
        string worktreePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(worktreePath))
            return (false, "Worktree path is required.");

        var res = await RunGitAsync(workspaceRoot, $"worktree remove --force \"{worktreePath.Trim()}\"", ct);
        return (res.ExitCode == 0, (res.StdOut + "\n" + res.StdErr).Trim());
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunGitAsync(
        string workingDir,
        string arguments,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = SafeGitInvocation.Arguments(arguments),
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        SafeGitInvocation.Apply(psi);

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        var stdOutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await stdOutTask, await stdErrTask);
    }
}
