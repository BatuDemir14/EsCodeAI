namespace EsCode.Api.Contracts;

/// <summary>
/// Approves (or, for revoke, withdraws) the project hooks of a workspace root. <see cref="Fingerprint"/> is the one
/// the dialog showed; approval is refused when the file changed since.
/// </summary>
public sealed record HookApprovalDto(string WorkspaceRoot, string? Fingerprint);
