using EsCode.Api.Contracts;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>Workspace checkpoints of a chat session: list, preview a restore, restore.</summary>
[ApiController]
[Route("api/chat/sessions/{sessionId}/checkpoints")]
public sealed class CheckpointsController : ControllerBase
{
    private readonly ICheckpointService _checkpoints;

    public CheckpointsController(ICheckpointService checkpoints)
    {
        _checkpoints = checkpoints;
    }

    [HttpGet]
    public async Task<ActionResult<CheckpointListResult>> List(string sessionId, CancellationToken ct)
    {
        var result = await _checkpoints.ListAsync(sessionId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>The files a restore would change right now. 404 for a checkpoint of another session or workspace.</summary>
    [HttpGet("{checkpointId}/preview")]
    public async Task<ActionResult<CheckpointPreview>> Preview(string sessionId, string checkpointId, CancellationToken ct)
    {
        var result = await _checkpoints.PreviewAsync(sessionId, checkpointId, ct);
        return result.Status == CheckpointOutcome.Ok
            ? Ok(result.Preview)
            : StatusCode(StatusFor(result.Status), new ApiError(result.Message ?? result.Status.ToString()));
    }

    /// <summary>
    /// 200 with the changed files; 404 unknown or foreign checkpoint; 409 while a turn runs or after a failed
    /// restore (body tells whether the workspace was rolled back); 503 when Git is not installed.
    /// </summary>
    [HttpPost("{checkpointId}/restore")]
    public async Task<ActionResult<CheckpointRestoreResult>> Restore(
        string sessionId,
        string checkpointId,
        [FromBody] RestoreCheckpointDto? dto,
        CancellationToken ct)
    {
        var mode = dto?.Mode ?? "files";
        if (mode is not ("files" or "filesAndChat"))
        {
            return BadRequest(new ApiError("mode must be 'files' or 'filesAndChat'."));
        }

        var result = await _checkpoints.RestoreAsync(sessionId, checkpointId, restoreChat: mode == "filesAndChat", ct);
        return result.Status == CheckpointOutcome.Ok ? Ok(result) : StatusCode(StatusFor(result.Status), result);
    }

    private static int StatusFor(CheckpointOutcome outcome) => outcome switch
    {
        CheckpointOutcome.NotFound => StatusCodes.Status404NotFound,
        CheckpointOutcome.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status409Conflict
    };
}
