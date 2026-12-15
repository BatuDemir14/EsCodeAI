using EsCode.Api.Contracts;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Sessions;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// Chat session management (issue #60): rename, pin and fork. Renaming and pinning only change metadata, so the
/// session keeps its place in the history (its updated time is not touched), as with the permission mode (#55).
/// </summary>
[ApiController]
[Route("api/chat/sessions")]
public sealed class ChatSessionsController : ControllerBase
{
    /// <summary>Longest title accepted; longer ones are refused rather than cut silently.</summary>
    public const int MaxTitleLength = 120;

    private readonly IChatRepository _chats;
    private readonly ChatSessionForker _forker;

    public ChatSessionsController(IChatRepository chats, ChatSessionForker forker)
    {
        _chats = chats;
        _forker = forker;
    }

    /// <summary>400 for an empty or too long title, 404 for an unknown session.</summary>
    [HttpPut("{id}/title")]
    public async Task<IActionResult> Rename(string id, [FromBody] SessionTitleDto body, CancellationToken ct)
    {
        var title = (body?.Title ?? string.Empty).Trim();
        if (title.Length == 0) return BadRequest(new { error = "Sohbet adı boş olamaz." });
        if (title.Length > MaxTitleLength) return BadRequest(new { error = $"Sohbet adı en çok {MaxTitleLength} karakter olabilir." });
        if (!await _chats.RenameSessionAsync(id, title, ct)) return NotFound();
        return Ok(new { id, title });
    }

    /// <summary>404 for an unknown session.</summary>
    [HttpPut("{id}/pinned")]
    public async Task<IActionResult> SetPinned(string id, [FromBody] SessionPinnedDto body, CancellationToken ct)
    {
        var pinned = body?.Pinned ?? false;
        if (!await _chats.SetPinnedAsync(id, pinned, ct)) return NotFound();
        return Ok(new { id, isPinned = pinned });
    }

    /// <summary>
    /// Creates a new session holding the messages before the given user message; the original is unchanged and
    /// files are not touched. 404 for an unknown session, 400 when the message is not one of its user messages.
    /// </summary>
    [HttpPost("{id}/fork")]
    public async Task<ActionResult<ChatForkResult>> Fork(string id, [FromBody] ForkSessionDto body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body?.MessageId)) return BadRequest(new { error = "Dallanılacak mesaj belirtilmedi." });
        var result = await _forker.ForkAsync(id, body.MessageId, ct);
        return result.Status switch
        {
            ChatForkStatus.SessionNotFound => NotFound(),
            ChatForkStatus.MessageNotFound => BadRequest(new { error = "Yalnızca bu sohbetteki bir kullanıcı mesajından dallanılabilir." }),
            _ => Ok(result)
        };
    }
}
