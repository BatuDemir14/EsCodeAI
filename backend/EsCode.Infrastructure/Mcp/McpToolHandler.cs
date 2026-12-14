using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using ModelContextProtocol;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// An MCP tool as the tool broker sees it. Offered only in modes that may change the workspace, unless the user
/// marked the tool read-only (the server's own annotations are not trusted). Every call passes the
/// <see cref="McpApprovalGate"/>; a refusal is written to the audit log. Errors, timeouts and crashes come back as a
/// failed tool result, never as an exception that ends the turn.
/// </summary>
internal sealed class McpToolHandler : IModeGatedToolHandler
{
    private readonly McpToolBinding _binding;
    private readonly McpApprovalGate _gate;
    private readonly IMcpClientManager _manager;
    private readonly IAuditRepository _audit;
    private readonly int _maxOutputChars;

    public McpToolHandler(McpToolBinding binding, McpApprovalGate gate, IMcpClientManager manager, IAuditRepository audit, int maxOutputChars)
    {
        _binding = binding;
        _gate = gate;
        _manager = manager;
        _audit = audit;
        _maxOutputChars = maxOutputChars;
    }

    public string Name => _binding.ExposedName;
    public string Description => _binding.Description;
    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.None;
    public object ParametersSchema => _binding.Schema;
    public bool IsConcurrencySafe => false;

    public bool IsAvailableIn(ModeProfile mode) =>
        mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) ||
        (_binding.Runtime.Definition.PolicyFor(_binding.ToolName).ReadOnly && mode.Permissions.HasFlag(ToolPermissionFlags.ReadFiles));

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        Dictionary<string, object?> arguments;
        try
        {
            arguments = McpToolResultFormatter.ParseArguments(argumentsJson);
        }
        catch (JsonException ex)
        {
            return new ToolExecutionResult(true, false, $"Invalid arguments for MCP tool '{Name}': {ex.Message}");
        }

        var refusal = await _gate.AuthorizeAsync(
            _binding,
            argumentsJson,
            context.SessionId,
            policy => _manager.SetToolPolicyAsync(_binding.ServerKey, _binding.ToolName, policy, ct),
            ct);
        if (refusal is not null)
        {
            await _audit.LogAsync(new AuditLogEntry
            {
                Category = "McpApproval",
                Action = Name,
                ModeId = context.ActiveMode.Id,
                Allowed = false,
                Details = $"Kullanıcı '{_binding.ServerName}' sunucusunun '{_binding.ToolName}' aracını reddetti (ya da onay verilemedi)."
            }, ct);
            return new ToolExecutionResult(
                false,
                false,
                $"User declined MCP tool '{Name}'. Respect the user's decision and do NOT retry the same call.");
        }

        try
        {
            var result = await _binding.Runtime.CallAsync(_binding.ToolName, arguments, ct);
            var text = McpToolResultFormatter.Format(_binding.ServerName, _binding.ToolName, result, _maxOutputChars);
            return new ToolExecutionResult(true, result.IsError != true, text);
        }
        catch (Exception ex) when (ex is McpException or TimeoutException or IOException or ObjectDisposedException or InvalidOperationException or HttpRequestException)
        {
            var text = McpToolResultFormatter.Wrap(_binding.ServerName, _binding.ToolName, $"MCP error: {ex.Message}", true, _maxOutputChars);
            return new ToolExecutionResult(true, false, text);
        }
    }
}
