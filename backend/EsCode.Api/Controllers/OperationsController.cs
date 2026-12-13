using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class OperationsController : ControllerBase
{
    private readonly IDiffReviewService _diffReviewService;
    private readonly IGitService _gitService;
    private readonly ITerminalService _terminalService;
    private readonly ISettingsService _settingsService;
    private readonly IRulesSkillsService _rulesSkillsService;
    private readonly IMultiAgentManager _multiAgentManager;
    private readonly IAgentOrchestrator _orchestrator;
    private readonly ITerminalApprovalService _terminalApprovalService;

    public OperationsController(
        IDiffReviewService diffReviewService,
        IGitService gitService,
        ITerminalService terminalService,
        ISettingsService settingsService,
        IRulesSkillsService rulesSkillsService,
        IMultiAgentManager multiAgentManager,
        IAgentOrchestrator orchestrator,
        ITerminalApprovalService terminalApprovalService)
    {
        _diffReviewService = diffReviewService;
        _gitService = gitService;
        _terminalService = terminalService;
        _settingsService = settingsService;
        _rulesSkillsService = rulesSkillsService;
        _multiAgentManager = multiAgentManager;
        _orchestrator = orchestrator;
        _terminalApprovalService = terminalApprovalService;
    }

    // Diff Review & Checkpoints
    [HttpGet("diffs")]
    public async Task<ActionResult<List<PendingDiffChange>>> GetDiffs(
        [FromQuery] string? workspacePath,
        [FromQuery] DiffReviewStatus? status,
        CancellationToken ct)
        => Ok(await _diffReviewService.GetDiffsAsync(workspacePath, status, ct));

    [HttpPost("diffs/{id}/accept")]
    public async Task<IActionResult> AcceptDiff(string id, CancellationToken ct)
    {
        try { return Ok(await _diffReviewService.AcceptDiffAsync(id, ct)); }
        catch (Exception ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("diffs/{id}/reject")]
    public async Task<IActionResult> RejectDiff(string id, CancellationToken ct)
    {
        try { return Ok(await _diffReviewService.RejectDiffAsync(id, ct)); }
        catch (Exception ex) { return BadRequest(new { error = ex.Message }); }
    }

    public sealed record BulkWorkspaceDto(string WorkspacePath);

    [HttpPost("diffs/accept-all")]
    public async Task<IActionResult> AcceptAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
        => Ok(new { count = await _diffReviewService.AcceptAllAsync(dto.WorkspacePath, ct) });

    [HttpPost("diffs/reject-all")]
    public async Task<IActionResult> RejectAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
        => Ok(new { count = await _diffReviewService.RejectAllAsync(dto.WorkspacePath, ct) });

    // Git & Source Control
    [HttpGet("git/status")]
    public async Task<ActionResult<GitStatusSummary>> GetGitStatus([FromQuery] string workspacePath, CancellationToken ct)
        => Ok(await _gitService.GetStatusAsync(workspacePath, ct));

    [HttpGet("git/diff")]
    public async Task<IActionResult> GetGitDiff(
        [FromQuery] string workspacePath,
        [FromQuery] string? path,
        [FromQuery] bool staged = false,
        CancellationToken ct = default)
        => Ok(new { diff = await _gitService.GetDiffAsync(workspacePath, path, staged, ct) });

    public sealed record GitFileActionDto(string WorkspacePath, string Path);
    public sealed record GitCommitDto(string WorkspacePath, string Message);
    public sealed record GitBranchDto(string WorkspacePath, string BranchName, bool CreateNew);
    public sealed record GenerateCommitMsgDto(string WorkspacePath, string? ProviderId, string? ModelId);

    [HttpPost("git/stage")]
    public async Task<IActionResult> Stage([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.StageAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/stage-all")]
    public async Task<IActionResult> StageAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        await _gitService.StageAllAsync(dto.WorkspacePath, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/unstage")]
    public async Task<IActionResult> Unstage([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.UnstageAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/discard")]
    public async Task<IActionResult> Discard([FromBody] GitFileActionDto dto, CancellationToken ct)
    {
        await _gitService.DiscardChangesAsync(dto.WorkspacePath, dto.Path, ct);
        return Ok(new { ok = true });
    }

    [HttpPost("git/commit")]
    public async Task<IActionResult> Commit([FromBody] GitCommitDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.CommitAsync(dto.WorkspacePath, dto.Message, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/generate-commit-message")]
    public async Task<IActionResult> GenerateCommitMessage([FromBody] GenerateCommitMsgDto dto, CancellationToken ct)
    {
        try
        {
            var message = await _orchestrator.GenerateCommitMessageAsync(dto.WorkspacePath, dto.ProviderId, dto.ModelId, ct);
            return Ok(new { message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("git/checkout")]
    public async Task<IActionResult> Checkout([FromBody] GitBranchDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.CheckoutBranchAsync(dto.WorkspacePath, dto.BranchName, dto.CreateNew, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/push")]
    public async Task<IActionResult> Push([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.PushAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/pull")]
    public async Task<IActionResult> Pull([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.PullAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/fetch")]
    public async Task<IActionResult> Fetch([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.FetchAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    public sealed record GitRemoteDto(string WorkspacePath, string RemoteUrl);

    [HttpGet("git/remote")]
    public async Task<IActionResult> GetRemote([FromQuery] string workspacePath, CancellationToken ct)
        => Ok(new { remoteUrl = await _gitService.GetRemoteUrlAsync(workspacePath, ct) });

    [HttpPost("git/remote")]
    public async Task<IActionResult> SetRemote([FromBody] GitRemoteDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.SetRemoteAsync(dto.WorkspacePath, dto.RemoteUrl, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    public sealed record GitStashDto(string WorkspacePath, string? Message = null);

    [HttpPost("git/stash")]
    public async Task<IActionResult> Stash([FromBody] GitStashDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.StashAsync(dto.WorkspacePath, dto.Message, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/stash-pop")]
    public async Task<IActionResult> StashPop([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.StashPopAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    [HttpPost("git/init")]
    public async Task<IActionResult> Init([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
    {
        var (success, output) = await _gitService.InitRepoAsync(dto.WorkspacePath, ct);
        return success ? Ok(new { success, output }) : BadRequest(new { error = output });
    }

    // Integrated Terminal
    public sealed record TerminalRunDto(string WorkspacePath, string Command, int TimeoutSeconds = 60);
    public sealed record TerminalApprovalDecisionDto(string Decision);

    [HttpPost("terminal/approvals/{approvalId}")]
    public IActionResult ResolveTerminalApproval(string approvalId, [FromBody] TerminalApprovalDecisionDto dto)
    {
        var decision = (dto.Decision ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "approve" or "approve_once" => TerminalApprovalDecision.ApproveOnce,
            "allow_always" or "approve_always" => TerminalApprovalDecision.ApproveAndAllowAlways,
            _ => TerminalApprovalDecision.Reject
        };

        var resolved = _terminalApprovalService.ResolveApproval(approvalId, decision);
        return Ok(new { resolved, decision = decision.ToString() });
    }

    [HttpPost("terminal/run")]
    public async Task<ActionResult<TerminalCommandResult>> RunTerminal([FromBody] TerminalRunDto dto, CancellationToken ct)
    {
        var settings = await _settingsService.GetSettingsAsync(ct);
        if (_terminalService.IsDeniedCommand(dto.Command, settings))
        {
            return BadRequest(new { error = "Command blocked by Security Denylist." });
        }

        try
        {
            var res = await _terminalService.RunCommandAsync(dto.WorkspacePath, dto.Command, dto.TimeoutSeconds, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("terminal/stream")]
    public async Task StreamTerminal([FromBody] TerminalRunDto dto, CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        var settings = await _settingsService.GetSettingsAsync(ct);
        if (_terminalService.IsDeniedCommand(dto.Command, settings))
        {
            var deniedJson = System.Text.Json.JsonSerializer.Serialize(new { type = "stderr", text = "Command blocked by Security Denylist." });
            await Response.WriteAsync($"data: {deniedJson}\n\n", ct);
            await Response.Body.FlushAsync(ct);
            return;
        }

        var isWindows = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = isWindows ? "powershell.exe" : "/bin/sh",
            WorkingDirectory = string.IsNullOrWhiteSpace(dto.WorkspacePath) ? Environment.CurrentDirectory : dto.WorkspacePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        if (isWindows)
        {
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(dto.Command);
        }
        else
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(dto.Command);
        }

        using var writeLock = new SemaphoreSlim(1, 1);
        async Task SendChunkAsync(string type, string text, int? exitCode = null)
        {
            await writeLock.WaitAsync(CancellationToken.None);
            try
            {
                var payload = System.Text.Json.JsonSerializer.Serialize(new { type, text, exitCode });
                await Response.WriteAsync($"data: {payload}\n\n", CancellationToken.None);
                await Response.Body.FlushAsync(CancellationToken.None);
            }
            catch { }
            finally { writeLock.Release(); }
        }

        using var proc = new System.Diagnostics.Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) _ = SendChunkAsync("stdout", e.Data + "\n"); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) _ = SendChunkAsync("stderr", e.Data + "\n"); };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try
        {
            await proc.WaitForExitAsync(ct);
            await SendChunkAsync("exit", string.Empty, proc.ExitCode);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            await SendChunkAsync("exit", "\n[Stopped by user (Ctrl+C)]\n", -1);
        }
    }

    // Customize: Rules, Skills, MCP
    [HttpGet("customize/rules")]
    public async Task<ActionResult<List<CustomRule>>> GetRules(CancellationToken ct)
        => Ok(await _rulesSkillsService.GetRulesAsync(ct));

    [HttpPost("customize/rules")]
    public async Task<ActionResult<CustomRule>> SaveRule([FromBody] CustomRule rule, CancellationToken ct)
        => Ok(await _rulesSkillsService.SaveRuleAsync(rule, ct));

    [HttpDelete("customize/rules/{id}")]
    public async Task<IActionResult> DeleteRule(string id, CancellationToken ct)
    {
        await _rulesSkillsService.DeleteRuleAsync(id, ct);
        return NoContent();
    }

    [HttpGet("customize/skills")]
    public async Task<ActionResult<List<AgentSkill>>> GetSkills([FromQuery] string? workspacePath, CancellationToken ct)
        => Ok(await _rulesSkillsService.GetSkillsAsync(workspacePath, ct));

    [HttpPost("customize/skills")]
    public async Task<ActionResult<AgentSkill>> SaveSkill([FromBody] AgentSkill skill, CancellationToken ct)
        => Ok(await _rulesSkillsService.SaveSkillAsync(skill, ct));

    [HttpDelete("customize/skills/{id}")]
    public async Task<IActionResult> DeleteSkill(string id, CancellationToken ct)
    {
        await _rulesSkillsService.DeleteSkillAsync(id, ct);
        return NoContent();
    }

    [HttpGet("customize/mcp")]
    public async Task<ActionResult<List<McpServerConfig>>> GetMcpServers(CancellationToken ct)
        => Ok(await _rulesSkillsService.GetMcpServersAsync(ct));

    [HttpPost("customize/mcp")]
    public async Task<ActionResult<McpServerConfig>> SaveMcpServer([FromBody] McpServerConfig server, CancellationToken ct)
        => Ok(await _rulesSkillsService.SaveMcpServerAsync(server, ct));

    [HttpDelete("customize/mcp/{id}")]
    public async Task<IActionResult> DeleteMcpServer(string id, CancellationToken ct)
    {
        await _rulesSkillsService.DeleteMcpServerAsync(id, ct);
        return NoContent();
    }

    // Multi-Agent Manager
    [HttpGet("agents/jobs")]
    public ActionResult<IReadOnlyList<AgentJob>> GetAgentJobs()
        => Ok(_multiAgentManager.GetJobs());

    [HttpPost("agents/jobs/{id}/cancel")]
    public IActionResult CancelAgentJob(string id)
        => Ok(new { cancelled = _multiAgentManager.CancelJob(id) });
}
