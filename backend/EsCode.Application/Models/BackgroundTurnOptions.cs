using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>
/// Set only by the background-job runner, never from a request body: the turn runs for an existing job, over the
/// job's own worktree workspace, with the job's token budget.
/// </summary>
public sealed record BackgroundTurnOptions(string JobId, Workspace Workspace, int TokenBudget);
