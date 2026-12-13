using EsCode.Application.Models;
using EsCode.Application.Services.Agent;

namespace EsCode.Application.Interfaces;

/// <summary>Verifies the files changed in a turn and decides whether the model must repair them.</summary>
public interface IVerificationCoordinator
{
    /// <summary>True when the turn has file changes that were not verified yet.</summary>
    bool ShouldVerify(AgentTurnState state);

    /// <summary>
    /// Emits the <c>verify_changes</c> tool events and result notices. Sets
    /// <see cref="AgentTurnState.VerificationRepairRequested"/> when another model round is needed.
    /// </summary>
    IAsyncEnumerable<AgentStreamEvent> VerifyAsync(AgentTurnState state, string turnText, int iteration);
}
