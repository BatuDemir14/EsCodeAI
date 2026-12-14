namespace EsCode.Benchmarks.Running;

/// <summary>How the agent's turn ended, as far as the stream events tell.</summary>
public static class StopReasons
{
    public const string Completed = "completed";
    public const string LoopGuard = "loop_guard";

    /// <summary>The agent's own round ceiling ended the turn.</summary>
    public const string AgentBudget = "agent_budget";

    public const string ModelError = "model_error";

    /// <summary>The runner cancelled the turn (a benchmark cap).</summary>
    public const string Cancelled = "cancelled";

    /// <summary>Anything this runner does not know, including stop reasons added to the agent later.</summary>
    public const string Other = "other";
}
