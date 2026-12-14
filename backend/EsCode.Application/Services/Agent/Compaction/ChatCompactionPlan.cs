using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>A decided compaction: which messages of a session a summary will replace.</summary>
/// <param name="AvailableInputBudget">Input budget of the conversation's model; sizes the summary.</param>
/// <param name="Manual">True when the user asked for it; the result then carries a new context estimate.</param>
public sealed record ChatCompactionPlan(
    ChatSession Session,
    CompactionRange Range,
    int AvailableInputBudget,
    bool Manual = false);
