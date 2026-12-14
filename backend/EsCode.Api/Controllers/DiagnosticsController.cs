using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using EsCode.Api.Contracts;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using Microsoft.AspNetCore.Mvc;

namespace EsCode.Api.Controllers;

/// <summary>
/// Language-server diagnostics for the editor (issue #17): the last diagnostics of a root or file, server states,
/// file open/save notifications, the user's explicit start/stop, and a server-sent-event stream of changes.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
public sealed class DiagnosticsController : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly ILanguageServerManager _servers;

    public DiagnosticsController(ILanguageServerManager servers)
    {
        _servers = servers;
    }

    [HttpGet]
    public ActionResult<DiagnosticsSnapshotDto> Get([FromQuery] string? workspacePath, [FromQuery] string? path)
    {
        if (InvalidRoot(workspacePath) is { } error) return error;
        return Ok(new DiagnosticsSnapshotDto(workspacePath!, _servers.GetDiagnostics(workspacePath!, string.IsNullOrWhiteSpace(path) ? null : path)));
    }

    [HttpGet("status")]
    public async Task<ActionResult<DiagnosticsStatusDto>> Status([FromQuery] string? workspacePath, CancellationToken ct)
    {
        if (InvalidRoot(workspacePath) is { } error) return error;
        return Ok(new DiagnosticsStatusDto(workspacePath!, await _servers.GetStatusAsync(workspacePath!, ct)));
    }

    /// <summary>The editor opened or saved a file: it is synced from disk, starting its server only if the policy allows.</summary>
    [HttpPost("documents")]
    public async Task<ActionResult<DiagnosticsStatusDto>> Document([FromBody] DiagnosticsDocumentDto dto, CancellationToken ct)
    {
        if (InvalidRoot(dto.WorkspacePath) is { } error) return error;
        if (string.IsNullOrWhiteSpace(dto.Path)) return BadRequest(new { error = "path is required." });
        await _servers.SyncDocumentAsync(dto.WorkspacePath, dto.Path, DiagnosticsTrigger.Editor, ct: ct);
        return Ok(new DiagnosticsStatusDto(dto.WorkspacePath, await _servers.GetStatusAsync(dto.WorkspacePath, ct)));
    }

    /// <summary>The user's explicit approval to start a server for a root (it runs project code, like a build).</summary>
    [HttpPost("servers/start")]
    public async Task<ActionResult<DiagnosticsStatusDto>> Start([FromBody] LanguageServerControlDto dto, CancellationToken ct)
    {
        if (InvalidRoot(dto.WorkspacePath) is { } error) return error;
        if (string.IsNullOrWhiteSpace(dto.Language)) return BadRequest(new { error = "language is required." });
        try
        {
            return Ok(new DiagnosticsStatusDto(dto.WorkspacePath, await _servers.StartAsync(dto.WorkspacePath, dto.Language, ct)));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("servers/stop")]
    public async Task<IActionResult> Stop([FromBody] LanguageServerControlDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.WorkspacePath)) return BadRequest(new { error = "workspacePath is required." });
        await _servers.StopAsync(dto.WorkspacePath, string.IsNullOrWhiteSpace(dto.Language) ? null : dto.Language, ct);
        return NoContent();
    }

    /// <summary>Server-sent events: every <see cref="DiagnosticsChange"/> of every root, until the client disconnects.</summary>
    [HttpGet("stream")]
    public async Task Stream(CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";

        var channel = Channel.CreateBounded<DiagnosticsChange>(new BoundedChannelOptions(1000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
        using var subscription = _servers.Subscribe(change => channel.Writer.TryWrite(change));

        await Response.WriteAsync(": connected\n\n", ct);
        await Response.Body.FlushAsync(ct);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
                heartbeat.CancelAfter(TimeSpan.FromSeconds(20));
                string frame;
                try
                {
                    var change = await channel.Reader.ReadAsync(heartbeat.Token);
                    frame = $"data: {JsonSerializer.Serialize(change, StreamJson)}\n\n";
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    frame = ": ping\n\n";
                }
                await Response.WriteAsync(frame, ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Client disconnected.
        }
    }

    private BadRequestObjectResult? InvalidRoot(string? workspacePath)
    {
        if (string.IsNullOrWhiteSpace(workspacePath)) return BadRequest(new { error = "workspacePath is required." });
        return Directory.Exists(workspacePath) ? null : BadRequest(new { error = $"Folder '{workspacePath}' does not exist." });
    }
}
