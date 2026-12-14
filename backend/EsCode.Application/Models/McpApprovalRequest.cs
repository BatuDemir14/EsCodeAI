namespace EsCode.Application.Models;

/// <summary>
/// What the user approves before a server from a workspace <c>.mcp.json</c> may start: the exact command, the
/// executable it resolves to and its arguments (or the URL), and the environment variables and headers with their
/// values. The values come from the project file, not from the user; long values are shortened here but the full
/// values are part of <see cref="Fingerprint"/>, so any change asks again.
/// </summary>
/// <param name="ResolvedExecutable">The file that would run (a path inside the workspace, a PATH lookup result, or a note that it was not found).</param>
/// <param name="RunsProjectFile">The command is a file of the project itself (for example <c>./server.sh</c>): approving runs project code.</param>
/// <param name="PreviousPoliciesReset">The server's definition changed since an earlier approval, so its earlier per-tool settings were dropped.</param>
public sealed record McpApprovalRequest(
    string Transport,
    string Command,
    string ResolvedExecutable,
    bool RunsProjectFile,
    IReadOnlyList<string> Args,
    IReadOnlyList<McpApprovalValue> Env,
    string Url,
    IReadOnlyList<McpApprovalValue> Headers,
    string ConfigPath,
    string Fingerprint,
    bool PreviousPoliciesReset);
