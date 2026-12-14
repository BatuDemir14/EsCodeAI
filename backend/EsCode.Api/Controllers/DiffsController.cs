using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class DiffsController : ControllerBase
{
    private readonly IDiffReviewService _diffReviewService;

    public DiffsController(
        IDiffReviewService diffReviewService)
    {
        _diffReviewService = diffReviewService;
    }

    [HttpGet("diffs")]
    public async Task<ActionResult<List<PendingDiffChange>>> GetDiffs(
        [FromQuery] string? workspacePath,
        [FromQuery] DiffReviewStatus? status,
        CancellationToken ct)
        => Ok(await _diffReviewService.GetDiffsAsync(workspacePath, status, ct));

    [HttpPost("diffs/{id}/accept")]
    [BadRequestOnError]
    public async Task<IActionResult> AcceptDiff(string id, CancellationToken ct)
    {
        return Ok(await _diffReviewService.AcceptDiffAsync(id, ct));
    }

    [HttpPost("diffs/{id}/reject")]
    [BadRequestOnError]
    public async Task<IActionResult> RejectDiff(string id, CancellationToken ct)
    {
        return Ok(await _diffReviewService.RejectDiffAsync(id, ct));
    }

    [HttpPost("diffs/accept-all")]
    public async Task<IActionResult> AcceptAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
        => Ok(new { count = await _diffReviewService.AcceptAllAsync(dto.WorkspacePath ?? string.Empty, ct) });

    [HttpPost("diffs/reject-all")]
    public async Task<IActionResult> RejectAll([FromBody] BulkWorkspaceDto dto, CancellationToken ct)
        => Ok(new { count = await _diffReviewService.RejectAllAsync(dto.WorkspacePath ?? string.Empty, ct) });
}
