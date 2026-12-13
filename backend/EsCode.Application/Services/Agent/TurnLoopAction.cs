namespace EsCode.Application.Services.Agent;

/// <summary>What the tool loop should do after a model answer without tool calls was inspected.</summary>
public enum TurnLoopAction
{
    /// <summary>No correction applied: carry on to verification / finish.</summary>
    Proceed,
    /// <summary>A corrective prompt was queued: run another model round.</summary>
    Retry,
    /// <summary>Give up and leave the loop.</summary>
    Stop
}
