using EsCode.Application.Services.Agent;

namespace EsCode.Application.Services.Observability;

/// <summary>Lets the orchestrator's outer loop reach the state of the turn its inner loop created.</summary>
public sealed class TracedTurn
{
    public AgentTurnState? State { get; set; }
}
