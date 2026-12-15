namespace EsCode.Application.Models;

/// <summary>
/// One action for the permission evaluator (issue #55). <paramref name="UserRequest"/> is the user's own message, the
/// only statement of intent. <paramref name="ProposedAction"/> was written by the agent model and
/// <paramref name="UntrustedContext"/> holds tool output and file content: both may carry text planted by an attacker,
/// so the evaluator receives them as delimited data and they can never make an action safer.
/// </summary>
/// <param name="ActionKind">terminal, mcp or web.</param>
public sealed record PermissionCheck(
    string ActionKind,
    string ProposedAction,
    string UserRequest,
    IReadOnlyList<string> UntrustedContext);
