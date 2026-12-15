using System.Text.Json.Serialization;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record ChatTurnRequest(
    string SessionId,
    string UserPrompt,
    string ModeId,
    string? ProviderId,
    string? ModelId,
    string? WorkspacePath,
    string? ActiveFilePath = null,
    string? ActiveFileContent = null,
    string? SelectedCode = null,
    List<string>? AttachedFiles = null,
    string? PlanToExecute = null,
    string? ApprovedPlanPath = null,
    // "off" | "low" | "medium" | "high"; anything else (or null) means off.
    string? ThinkingLevel = null,
    string? WorkspaceId = null,
    // Permission mode of the session ("ask" | "accept_edits" | "auto", issue #55); null keeps the stored one
    // (a new session takes the settings default). Unknown values are treated as null.
    string? PermissionMode = null)
{
    /// <summary>Background job turn (issue #18); never bound from JSON, so a client cannot redirect a chat turn.</summary>
    [JsonIgnore]
    public BackgroundTurnOptions? Background { get; init; }
}
