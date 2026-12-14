namespace EsCode.Api.Contracts;

/// <summary>The fingerprint shown in the approval dialog; the approval only applies if the configuration still matches it.</summary>
public sealed record McpApproveDto(string Fingerprint);
