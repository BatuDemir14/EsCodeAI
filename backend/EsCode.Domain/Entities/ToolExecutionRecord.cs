using System.Text.Json.Serialization;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Domain.Entities;

public sealed class ToolExecutionRecord
{
    public string CallId { get; set; } = Guid.NewGuid().ToString("N");
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public string ResultContent { get; set; } = string.Empty;
    public bool Allowed { get; set; } = true;
    public bool Success { get; set; } = true;
    public long DurationMs { get; set; }

    /// <summary>
    /// Structured result for the app to render as a card (JSON), when the tool has one. Never part of what
    /// the model reads; that is <see cref="ResultContent"/>.
    /// </summary>
    public string? DisplayJson { get; set; }

    /// <summary>
    /// Set by the agent loop when the call read a dotenv file (by its resolved real path) or its result looks like
    /// dotenv content (issue #59). Exports then leave the result out entirely; nothing else changes.
    /// </summary>
    public bool ContainsSecretsHint { get; set; }

    /// <summary>
    /// Hooks that ran around this call (issue #16). Carried from the tool broker to the tool loop, which streams
    /// each as a <c>hook</c> event; never stored with the message and never part of what the model reads.
    /// </summary>
    [JsonIgnore]
    public List<HookRunInfo>? HookRuns { get; set; }

    /// <summary>
    /// Decisions of the permission layer about this call (issue #55). Carried from the tool broker to the turn trace;
    /// never stored with the message and never part of what the model reads.
    /// </summary>
    [JsonIgnore]
    public List<PermissionDecisionInfo>? PermissionDecisions { get; set; }
}
