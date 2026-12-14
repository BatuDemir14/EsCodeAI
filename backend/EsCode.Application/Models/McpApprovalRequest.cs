namespace EsCode.Application.Models;

/// <summary>
/// What the user approves before a server from a workspace <c>.mcp.json</c> may start: the exact command and
/// arguments (or URL), and the names of the environment variables and headers it sets. Values are not shown,
/// but they are part of <see cref="Fingerprint"/>, so any change asks again.
/// </summary>
public sealed record McpApprovalRequest(
    string Transport,
    string Command,
    IReadOnlyList<string> Args,
    IReadOnlyList<string> EnvNames,
    string Url,
    IReadOnlyList<string> HeaderNames,
    string ConfigPath,
    string Fingerprint);
