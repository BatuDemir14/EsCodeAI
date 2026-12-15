using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <param name="Kind"><c>terminal</c> (a command line), <c>web</c> (see <see cref="KindWeb"/>), <c>mcp</c> (an MCP tool call: <paramref name="Command"/> is the
/// tool and its arguments, <paramref name="WorkingDirectory"/> the server name), <c>edit</c> (see <see cref="KindEdit"/>) or <c>delete</c> (see <see cref="KindDelete"/>).</param>
/// <param name="Guard">For <c>edit</c> and <c>delete</c>: the protection rules that fired and what they found.</param>
public sealed record PendingTerminalApprovalDto(
    string ApprovalId,
    string Command,
    string WorkingDirectory,
    string Reason,
    string Kind = PendingTerminalApprovalDto.KindTerminal,
    ApprovalGuardInfo? Guard = null)
{
    public const string KindTerminal = "terminal";
    public const string KindMcp = "mcp";

    /// <summary>A <c>web_fetch</c> to a host not approved yet: <c>Command</c> is the full URL, <c>WorkingDirectory</c> the exact host the approval covers.</summary>
    public const string KindWeb = "web";

    /// <summary>
    /// A file change that touches protected content (issue #52): <c>Command</c> is the file's workspace address,
    /// <c>WorkingDirectory</c> the root folder. Can only be approved once.
    /// </summary>
    public const string KindEdit = "edit";

    /// <summary>
    /// A terminal command that deletes, moves or overwrites files (issue #52): <c>Command</c> is the command line,
    /// <c>WorkingDirectory</c> the folder it runs in. Asked whatever the terminal policy is; can only be approved once.
    /// </summary>
    public const string KindDelete = "delete";

    /// <summary>True for the kinds that only accept a one-time approval.</summary>
    public static bool IsGuardedKind(string? kind) => kind is KindEdit or KindDelete;
}
