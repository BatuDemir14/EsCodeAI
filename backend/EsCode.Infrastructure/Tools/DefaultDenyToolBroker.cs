using System.Diagnostics;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

public sealed class DefaultDenyToolBroker : IToolBroker
{
    /// <summary>A structured result larger than this is dropped; the text result is kept.</summary>
    private const int MaxDisplayJsonChars = 400_000;

    private readonly Dictionary<string, IToolHandler> _handlers;
    private readonly IModePolicyService _modePolicyService;
    private readonly IAuditRepository _auditRepository;

    public DefaultDenyToolBroker(
        IEnumerable<IToolHandler> handlers,
        IModePolicyService modePolicyService,
        IAuditRepository auditRepository)
    {
        _handlers = handlers.ToDictionary(h => h.Name, StringComparer.OrdinalIgnoreCase);
        _modePolicyService = modePolicyService;
        _auditRepository = auditRepository;
    }

    public IReadOnlyList<LlmToolDefinition> GetPermittedTools(ModeProfile mode, AppSettings settings)
    {
        return _handlers.Values
            .Where(h => h.IsAvailable && _modePolicyService.IsPermissionGranted(mode, h.RequiredPermissions, settings))
            .Select(h => new LlmToolDefinition(h.Name, h.Description, h.ParametersSchema))
            .ToList();
    }

    public bool IsToolConcurrencySafe(string toolName)
    {
        return _handlers.TryGetValue(toolName, out var handler) && handler.IsConcurrencySafe;
    }

    public async Task<ToolExecutionRecord> ExecuteToolAsync(
        LlmToolCall call,
        ToolExecutionContext context,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        if (!_handlers.TryGetValue(call.Name, out var handler))
        {
            sw.Stop();
            await LogAuditAsync(call.Name, context.ActiveMode.Id, false, "Unknown tool rejected by Default-Deny Broker.", ct);
            return new ToolExecutionRecord
            {
                CallId = call.Id,
                ToolName = call.Name,
                ArgumentsJson = call.ArgumentsJson,
                Allowed = false,
                Success = false,
                DurationMs = sw.ElapsedMilliseconds,
                ResultContent = $"ToolBroker Denied: Unknown tool '{call.Name}'."
            };
        }

        if (!_modePolicyService.IsPermissionGranted(context.ActiveMode, handler.RequiredPermissions, context.Settings))
        {
            sw.Stop();
            var reason = $"Permission '{handler.RequiredPermissions}' is NOT granted in '{context.ActiveMode.Name}' mode (or disabled in Settings).";
            await LogAuditAsync(handler.Name, context.ActiveMode.Id, false, reason, ct);
            return new ToolExecutionRecord
            {
                CallId = call.Id,
                ToolName = handler.Name,
                ArgumentsJson = call.ArgumentsJson,
                Allowed = false,
                Success = false,
                DurationMs = sw.ElapsedMilliseconds,
                ResultContent = $"ToolBroker Permission Denied: {reason}"
            };
        }

        try
        {
            var result = await handler.ExecuteAsync(call.ArgumentsJson, context, ct);
            sw.Stop();

            await LogAuditAsync(
                handler.Name,
                context.ActiveMode.Id,
                result.Allowed,
                $"{(result.Success ? "OK" : "ERR")} ({sw.ElapsedMilliseconds}ms)",
                ct);

            string payload = CapToolOutput(result.Output, maxChars: 22000);
            if (result.CreatedDiffs is { Count: > 0 })
            {
                payload = JsonSerializer.Serialize(new
                {
                    message = CapToolOutput(result.Output, maxChars: 4000),
                    __diffs = result.CreatedDiffs
                });
            }
            else if (result.CreatedDiff is not null)
            {
                payload = JsonSerializer.Serialize(new
                {
                    message = CapToolOutput(result.Output, maxChars: 4000),
                    __diff = result.CreatedDiff
                });
            }

            return new ToolExecutionRecord
            {
                CallId = call.Id,
                ToolName = handler.Name,
                ArgumentsJson = call.ArgumentsJson,
                Allowed = result.Allowed,
                Success = result.Success,
                DurationMs = sw.ElapsedMilliseconds,
                ResultContent = payload,
                DisplayJson = result.DisplayJson is { Length: <= MaxDisplayJsonChars } display ? display : null
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            await LogAuditAsync(handler.Name, context.ActiveMode.Id, false, ex.Message, ct);
            return new ToolExecutionRecord
            {
                CallId = call.Id,
                ToolName = handler.Name,
                ArgumentsJson = call.ArgumentsJson,
                Allowed = !(ex is UnauthorizedAccessException),
                Success = false,
                DurationMs = sw.ElapsedMilliseconds,
                ResultContent = $"Tool Error: {ex.Message}"
            };
        }
    }

    private static string CapToolOutput(string output, int maxChars)
    {
        if (string.IsNullOrEmpty(output) || output.Length <= maxChars) return output ?? string.Empty;
        int head = (int)(maxChars * 0.75);
        int tail = maxChars - head;
        return $"{output[..head]}\n... [tool output capped: {output.Length - maxChars} chars omitted] ...\n{output[^tail..]}";
    }

    private Task LogAuditAsync(string toolName, string modeId, bool allowed, string details, CancellationToken ct)
    {
        return _auditRepository.LogAsync(new AuditLogEntry
        {
            Category = "ToolBroker",
            Action = toolName,
            ModeId = modeId,
            Allowed = allowed,
            Details = details
        }, ct);
    }
}
