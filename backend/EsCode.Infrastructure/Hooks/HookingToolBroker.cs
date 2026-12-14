using System.Text.Json;
using System.Text.Json.Nodes;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Hooks;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using EsCode.Infrastructure.Tools;

namespace EsCode.Infrastructure.Hooks;

/// <summary>
/// Wraps the <see cref="DefaultDenyToolBroker"/> with the PreToolUse and PostToolUse hooks (issue #16), so no tool
/// needs to know about hooks. Hooks only run for calls the mode permits; they see the arguments the model sent
/// (already validated) and can only block a call or let it go on through the normal pipeline, which still asks
/// for every approval it would ask for: a hook can never approve, change arguments or widen permissions. PostToolUse
/// output is appended to the result as a delimited, untrusted block.
/// </summary>
public sealed class HookingToolBroker : IToolBroker
{
    private static readonly string[] PathProperties = ["path", "file_path", "filePath", "filename", "file"];

    private readonly DefaultDenyToolBroker _inner;
    private readonly IHookDispatcher _dispatcher;
    private readonly IWorkspaceService _workspaceService;

    public HookingToolBroker(DefaultDenyToolBroker inner, IHookDispatcher dispatcher, IWorkspaceService workspaceService)
    {
        _inner = inner;
        _dispatcher = dispatcher;
        _workspaceService = workspaceService;
    }

    public IReadOnlyList<LlmToolDefinition> GetPermittedTools(ModeProfile mode, AppSettings settings) =>
        _inner.GetPermittedTools(mode, settings);

    // Must forward explicitly: the interface's default body drops the workspace, and with it every MCP tool.
    public IReadOnlyList<LlmToolDefinition> GetPermittedTools(ModeProfile mode, AppSettings settings, EsCode.Domain.Entities.Workspace? workspace) =>
        _inner.GetPermittedTools(mode, settings, workspace);

    public bool IsToolConcurrencySafe(string toolName) => _inner.IsToolConcurrencySafe(toolName);

    public async Task<ToolExecutionRecord> ExecuteToolAsync(LlmToolCall call, ToolExecutionContext context, CancellationToken ct = default)
    {
        bool permitted = _inner.GetPermittedTools(context.ActiveMode, context.Settings, context.Workspace)
            .Any(t => t.Name.Equals(call.Name, StringComparison.OrdinalIgnoreCase));
        if (!permitted)
        {
            return await _inner.ExecuteToolAsync(call, context, ct);
        }

        var invocation = new HookInvocation(
            HookEvents.PreToolUse,
            context.Workspace,
            context.Settings,
            context.SessionId,
            IsReadOnlyMode: !context.ActiveMode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles),
            ToolName: call.Name,
            ToolInputJson: call.ArgumentsJson,
            FilePaths: ExtractFilePaths(call.ArgumentsJson, context));

        var pre = await _dispatcher.RunAsync(invocation, ct);
        if (pre.Blocked)
        {
            return new ToolExecutionRecord
            {
                CallId = call.Id,
                ToolName = call.Name,
                ArgumentsJson = call.ArgumentsJson,
                Allowed = false,
                Success = false,
                DurationMs = pre.Runs.Sum(r => r.DurationMs),
                ResultContent = HookText.BlockedToolResult(pre.Reason),
                HookRuns = pre.Runs.ToList()
            };
        }

        var record = await _inner.ExecuteToolAsync(call, context, ct);
        var runs = new List<HookRunInfo>(pre.Runs);
        if (record.Allowed && record.Success)
        {
            var post = await _dispatcher.RunAsync(
                invocation with { Event = HookEvents.PostToolUse, ToolResult = MessageOf(record.ResultContent) },
                ct);
            runs.AddRange(post.Runs);
            record.DurationMs += post.Runs.Sum(r => r.DurationMs);
            if (post.Feedback is not null)
            {
                record.ResultContent = AppendToMessage(record.ResultContent, HookText.PostToolAppendix(post.Feedback));
            }
        }
        record.DurationMs += pre.Runs.Sum(r => r.DurationMs);
        record.HookRuns = runs.Count > 0 ? runs : null;
        return record;
    }

    /// <summary>Absolute paths (inside the workspace) the call names; at most <see cref="HookDispatcher.MaxFilesPerCall"/>.</summary>
    private List<string>? ExtractFilePaths(string argumentsJson, ToolExecutionContext context)
    {
        var addresses = new List<string>();
        try
        {
            var root = JsonElement.Parse(argumentsJson);
            if (root.ValueKind != JsonValueKind.Object) return null;
            AddPaths(root, addresses);
            if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in files.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object))
                {
                    AddPaths(item, addresses);
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        var paths = new List<string>();
        foreach (var address in addresses.Distinct(StringComparer.Ordinal))
        {
            try
            {
                var full = _workspaceService.ResolveLocation(context.Workspace, address).FullPath;
                if (!paths.Contains(full, StringComparer.Ordinal)) paths.Add(full);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or IOException or InvalidOperationException or NotSupportedException)
            {
                // A path outside the workspace is never handed to a hook; the tool itself reports the error.
            }
            if (paths.Count >= HookDispatcher.MaxFilesPerCall) break;
        }
        return paths.Count > 0 ? paths : null;
    }

    private static void AddPaths(JsonElement element, List<string> addresses)
    {
        foreach (var name in PathProperties)
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(value.GetString()))
            {
                addresses.Add(value.GetString()!);
                return;
            }
        }
    }

    /// <summary>The text part of a result that carries proposed diffs as JSON (<c>{ message, __diff }</c>).</summary>
    private static string MessageOf(string resultContent) =>
        TryParseDiffEnvelope(resultContent) is { } envelope && envelope["message"] is JsonValue message &&
        message.TryGetValue<string>(out var text)
            ? text
            : resultContent;

    /// <summary>Appends to the message of a diff envelope (so the diffs are still extracted), or to plain text.</summary>
    private static string AppendToMessage(string resultContent, string appendix)
    {
        if (TryParseDiffEnvelope(resultContent) is { } envelope)
        {
            var message = envelope["message"] is JsonValue m && m.TryGetValue<string>(out var text) ? text : string.Empty;
            envelope["message"] = message + appendix;
            return envelope.ToJsonString();
        }
        return resultContent + appendix;
    }

    private static JsonObject? TryParseDiffEnvelope(string resultContent)
    {
        if (!resultContent.Contains("\"__diff", StringComparison.Ordinal)) return null;
        try
        {
            return JsonNode.Parse(resultContent) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
