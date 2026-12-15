using EsCode.Application.Services.Agent;

namespace EsCode.Application.Interfaces;

/// <summary>
/// Takes the trace of a finished turn and writes it in the background, so a turn never waits for the database.
/// Submitting never throws.
/// </summary>
public interface ITurnTraceSink
{
    void Submit(AgentTurnState state);

    /// <summary>Completes when every trace submitted so far is written (tests, shutdown).</summary>
    Task FlushAsync(CancellationToken ct = default);
}
