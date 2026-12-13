using EsCode.Application.Services.Agent;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent;

public sealed class MultitaskCoordinatorTests : IDisposable
{
    private const string BroadPrompt = "Refactor the backend api, add database migration and unit test coverage, also update frontend.";
    private readonly AgentTestHost _host = new();

    [Fact]
    public void ShouldSpawn_IsFalse_ForMissingOrTrivialWorkspace_AndShortPrompts()
    {
        Assert.False(MultitaskCoordinator.ShouldSpawnSubAgents(BroadPrompt, string.Empty));
        Assert.False(MultitaskCoordinator.ShouldSpawnSubAgents(BroadPrompt, Path.Combine(_host.Workspace, "missing")));
        Assert.False(MultitaskCoordinator.ShouldSpawnSubAgents(BroadPrompt, _host.Workspace)); // empty workspace

        _host.WriteFile("a.txt", "a");
        _host.WriteFile("b.txt", "b");
        Assert.False(MultitaskCoordinator.ShouldSpawnSubAgents("fix api", _host.Workspace));
        Assert.False(MultitaskCoordinator.ShouldSpawnSubAgents("Please rename this variable to something nicer", _host.Workspace));
    }

    [Fact]
    public void ShouldSpawn_IsTrue_ForBroadMultiScopeRequests_AndMatchesTheOrchestratorForwarder()
    {
        _host.WriteFile("a.txt", "a");
        _host.WriteFile("b.txt", "b");

        Assert.True(MultitaskCoordinator.ShouldSpawnSubAgents(BroadPrompt, _host.Workspace));
        Assert.Equal(
            MultitaskCoordinator.ShouldSpawnSubAgents(BroadPrompt, _host.Workspace),
            EsCode.Application.Services.AgentOrchestrator.ShouldSpawnMultitaskSubAgents(BroadPrompt, _host.Workspace));
    }

    [Fact]
    public async Task Run_StartsSubAgents_CompletesThem_AndReturnsTheirBriefsInAnInternalEvent()
    {
        var state = await _host.CreateStateAsync("multitask", BroadPrompt);
        _host.Llm.EnqueueText("brief one");
        _host.Llm.EnqueueText("brief two");

        var events = await AgentTestHost.CollectAsync(_host.Get<MultitaskCoordinator>().RunAsync(
            state.MainJob, BroadPrompt, state.Workspace, state.Provider, state.ApiKey, state.ModelId, state.Settings, default));

        Assert.Equal(
            new[] { "subagent", "subagent", "subagent", "subagent", MultitaskCoordinator.InternalSummaryEventType },
            events.Select(e => e.Type).ToArray());
        Assert.All(events.Take(4), e => Assert.Equal(state.MainJob.Id, e.SubAgent!.ParentJobId));
        Assert.All(events.Skip(2).Take(2), e => Assert.Equal(AgentTaskStatus.Completed, e.SubAgent!.Status));
        Assert.Contains("### Research Sub-Agent (Architecture & Codebase Explorer)", events[4].Text);
        Assert.Contains("### Design & Edge-Case Sub-Agent", events[4].Text);
        Assert.Contains("brief one", events[4].Text);
        Assert.Contains("brief two", events[4].Text);
    }

    [Fact]
    public async Task Run_ReportsAFailingSubAgent_WithoutFailingTheTurn()
    {
        var state = await _host.CreateStateAsync("multitask", BroadPrompt);
        _host.Llm.EnqueueFailure(new HttpRequestException("sub-agent provider down"));
        _host.Llm.EnqueueFailure(new HttpRequestException("sub-agent provider down"));

        var events = await AgentTestHost.CollectAsync(_host.Get<MultitaskCoordinator>().RunAsync(
            state.MainJob, BroadPrompt, state.Workspace, state.Provider, state.ApiKey, state.ModelId, state.Settings, default));

        Assert.All(events.Skip(2).Take(2), e => Assert.Equal(AgentTaskStatus.Failed, e.SubAgent!.Status));
        Assert.Contains("Sub-agent warning: sub-agent provider down", events[^1].Text);
    }

    public void Dispose() => _host.Dispose();
}
