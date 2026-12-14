using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <param name="Kind"><c>terminal</c> (a command line), <c>web</c> (see <see cref="KindWeb"/>) or <c>mcp</c> (an MCP tool call: <paramref name="Command"/> is the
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

    /// <summary>A <c>web_fetch</c> to a host not approved yet: <c>Command</c> is the full URL, <c>WorkingDirectory</c> the exact host the approval covers.</summary>
    public const string KindWeb = "web";
}
