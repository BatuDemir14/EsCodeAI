using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <param name="Kind"><c>terminal</c> (a command line) or <c>mcp</c> (an MCP tool call: <paramref name="Command"/> is the
/// tool and its arguments, <paramref name="WorkingDirectory"/> the server name).</param>
public sealed record PendingTerminalApprovalDto(
    string ApprovalId,
    string Command,
    string WorkingDirectory,
    string Reason,
    string Kind = PendingTerminalApprovalDto.KindTerminal)
{
    public const string KindTerminal = "terminal";
    public const string KindMcp = "mcp";
}
