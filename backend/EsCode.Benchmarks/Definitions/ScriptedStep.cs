namespace EsCode.Benchmarks.Definitions;

/// <summary>One scripted model response: tool calls, or a final text.</summary>
public sealed record ScriptedStep
{
    public IReadOnlyList<ScriptedToolCall> ToolCalls { get; init; } = [];

    public string? Text { get; init; }

    /// <summary>The step is replayed for every further model call (looping scripts).</summary>
    public bool RepeatForever { get; init; }
}
