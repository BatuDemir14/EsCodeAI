namespace EsCode.Api.Contracts;

/// <summary>The key of the saved hook; a workspace file needs a new approval before its hooks run.</summary>
public sealed record HookEntrySavedDto(string Key, bool NeedsApproval);
