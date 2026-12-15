namespace EsCode.Domain.Entities;

/// <summary>
/// One step of the agent's to-do list (the <c>update_todos</c> tool). <see cref="Content"/> is model output:
/// it is shown as plain text and sent back to the model only as delimited data.
/// </summary>
public sealed class TodoItem
{
    public const string Pending = "pending";
    public const string InProgress = "in_progress";
    public const string Completed = "completed";

    public string Id { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;

    /// <summary>One of <see cref="Pending"/>, <see cref="InProgress"/>, <see cref="Completed"/>.</summary>
    public string Status { get; set; } = Pending;
}
