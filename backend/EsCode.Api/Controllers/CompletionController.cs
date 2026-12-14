using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Completion;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>Inline (ghost text) completion for the editor.</summary>
[ApiController]
[Route("api/completion")]
public sealed class CompletionController : ControllerBase
{
    private readonly IInlineCompletionService _completionService;

    public CompletionController(IInlineCompletionService completionService) => _completionService = completionService;

    /// <summary>
    /// One suggestion for the cursor position. Aborting the HTTP request cancels the model call; provider
    /// failures come back as an empty suggestion with a status, never as an error.
    /// </summary>
    [HttpPost("inline")]
    public async Task<ActionResult<InlineCompletionResponse>> Inline([FromBody] InlineCompletionRequest request, CancellationToken ct)
    {
        var error = InlineCompletionRequestValidator.Validate(request);
        if (error is not null)
        {
            return BadRequest(new ApiError(error));
        }
        return Ok(await _completionService.CompleteAsync(request, ct));
    }

    /// <summary>Calls, tokens and estimated cost of inline completions since the backend started.</summary>
    [HttpGet("usage")]
    public ActionResult<InlineCompletionUsage> Usage() => Ok(_completionService.GetUsage());
}
