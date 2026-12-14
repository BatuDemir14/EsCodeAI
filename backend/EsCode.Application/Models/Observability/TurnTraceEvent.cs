namespace EsCode.Application.Models.Observability;

/// <summary>Something that happened in a turn besides model and tool calls (compaction, checkpoint, hook, notice, error).</summary>
/// <param name="OffsetMs">Milliseconds from the start of the turn.</param>
/// <param name="Type">compaction_start, compaction, compaction_failed, checkpoint, notice, hook, approval_requested, error or stop.</param>
/// <param name="Text">Short description; capped.</param>
public sealed record TurnTraceEvent(long OffsetMs, string Type, string? Text);
