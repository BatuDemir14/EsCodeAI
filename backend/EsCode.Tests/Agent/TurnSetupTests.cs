using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

/// <summary>TurnInitializer, ProviderModelResolver, TokenBudgetCalculator and AgentText.</summary>
public sealed class TurnSetupTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    [Fact]
    public async Task Initializer_CreatesTheSession_TitlesIt_AndRegistersTheUserMessage()
    {
        var state = await _host.CreateStateAsync("agent", "Add a dark mode toggle to the settings page of the app", sessionId: "sess-init");

        var stored = await _host.Get<IChatRepository>().GetSessionAsync("sess-init");
        Assert.NotNull(stored);
        Assert.Equal("Add a dark mode toggle to the settings page ...", stored!.Title);
        Assert.Equal("agent", stored.ActiveModeId);
        Assert.Equal("mock-model", stored.ModelId);
        Assert.Empty(stored.Messages); // the user message is persisted lazily by the loop
        Assert.Same(state.UserMessage, state.Session.Messages[^1]);
        Assert.False(state.UserMessagePersisted);
        Assert.Equal(state.Session.Id, state.MainJob.SessionId);
    }

    [Fact]
    public async Task Initializer_BuildsConversation_Tools_AndIterationBudget()
    {
        var agent = await _host.CreateStateAsync("agent", "Fix it");
        var ask = await _host.CreateStateAsync("ask", "Explain it");

        Assert.Equal("system", agent.LlmMessages[0].Role);
        Assert.Equal(agent.SystemPrompt, agent.LlmMessages[0].Content);
        Assert.EndsWith("Fix it", agent.LlmMessages[^1].Content);
        Assert.Equal(agent.LlmMessages.Count, agent.InitialMessageCount);
        Assert.Equal(18, agent.MaxIterations);
        Assert.False(agent.IsApprovedPlanExecution);
        Assert.Contains(agent.PermittedTools, t => t.Name == "write_file");
        Assert.DoesNotContain(ask.PermittedTools, t => t.Name == "write_file");
        Assert.Same(_host.Llm, agent.LlmClient);
        Assert.True(agent.AvailableInputBudget > 0 && agent.MaxOutputTokens > 0);
    }

    [Fact]
    public async Task Initializer_FallsBackToTheActiveWorkspace_AndRejectsABadPlanPath()
    {
        var settingsService = _host.Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        settings.ActiveWorkspacePath = _host.Workspace;
        await settingsService.SaveSettingsAsync(settings);
        var initializer = _host.Get<TurnInitializer>();

        var state = await initializer.CreateStateAsync(new ChatTurnRequest("s-ws", "hello", "ask", "local-lmstudio", "mock-model", string.Empty));
        Assert.Equal(_host.Workspace, state.Workspace);

        await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.CreateStateAsync(
            new ChatTurnRequest("s-bad", "build", "agent", "local-lmstudio", "mock-model", _host.Workspace, ApprovedPlanPath: "../evil.md")));
    }

    [Fact]
    public async Task ProviderResolver_HonoursExplicitProviderAndModel()
    {
        var settings = await _host.Get<ISettingsService>().GetSettingsAsync();

        var (provider, _, modelId) = await _host.Get<IProviderModelResolver>().ResolveAsync("local-lmstudio", "custom-model", settings);

        Assert.Equal("local-lmstudio", provider.Id);
        Assert.Equal("custom-model", modelId);
    }

    [Fact]
    public async Task ProviderResolver_FallsBackToDefaultProviderAndItsDefaultModel()
    {
        var settingsService = _host.Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        var expected = (await settingsService.GetProvidersAsync()).First(p => p.IsEnabled && p.Id == settings.DefaultProviderId);

        var (provider, _, modelId) = await _host.Get<IProviderModelResolver>().ResolveAsync("no-such-provider", null, settings);

        Assert.Equal(expected.Id, provider.Id);
        Assert.Equal(string.IsNullOrWhiteSpace(expected.DefaultModel) ? settings.DefaultModelId : expected.DefaultModel, modelId);
    }

    [Fact]
    public async Task ProviderResolver_FindsTheProviderThatOwnsAModel_AndFailsWithoutEnabledProviders()
    {
        var settingsService = _host.Get<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        await settingsService.SaveProviderAsync(new LlmProviderConfig
        {
            Id = "second",
            Name = "Second",
            DefaultModel = "second-default",
            Models = { new LlmModelInfo { Id = "special-model" } }
        }, null);
        var resolver = _host.Get<IProviderModelResolver>();

        var (provider, _, modelId) = await resolver.ResolveAsync(null, "special-model", settings);
        Assert.Equal("second", provider.Id);
        Assert.Equal("special-model", modelId);

        foreach (var p in await settingsService.GetProvidersAsync())
        {
            p.IsEnabled = false;
            await settingsService.SaveProviderAsync(p, null);
        }
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveAsync(null, null, settings));
        Assert.StartsWith("No enabled LLM providers configured", ex.Message);
    }

    [Theory]
    [InlineData(32768, 4096, 8192)]
    [InlineData(4096, null, 8192)]
    [InlineData(0, 0, 0)]
    [InlineData(1_000_000, 64000, 200000)]
    [InlineData(512, 4096, 4096)]
    public void TokenBudget_AlwaysFitsTheWindow_AndMatchesTheOrchestratorForwarder(int window, int? modelMax, int desired)
    {
        var (input, output) = TokenBudgetCalculator.Calculate(window, modelMax, desired);

        int effectiveWindow = window > 0 ? window : 32768;
        Assert.True(input > 0 && output > 0);
        Assert.True(input + output <= effectiveWindow, $"{input}+{output} > {effectiveWindow}");
        Assert.True(output <= Math.Max(128, (int)(effectiveWindow * 0.40)));
        Assert.Equal((input, output), AgentOrchestrator.CalculateTokenBudgets(window, modelMax, desired));
    }

    [Fact]
    public void TokenBudget_UsesModelMetadata_OrDefaultsForUnknownModels()
    {
        var provider = new LlmProviderConfig { Models = { new LlmModelInfo { Id = "Big", ContextWindow = 200000, MaxOutputTokens = 16000 } } };
        var settings = new AppSettings { DefaultMaxTokens = 8192 };

        Assert.Equal(TokenBudgetCalculator.Calculate(200000, 16000, 8192), TokenBudgetCalculator.Resolve(provider, "big", settings));
        Assert.Equal(TokenBudgetCalculator.Calculate(32768, null, 8192), TokenBudgetCalculator.Resolve(provider, "unknown", settings));
        Assert.Equal(8192, TokenBudgetCalculator.Resolve(provider, "big", settings).MaxOutputTokens);
    }

    [Fact]
    public void AgentText_BuildsTitles_Truncates_AndStripsMarkers()
    {
        Assert.Equal("New Chat", AgentText.BuildTitle("  \n "));
        Assert.Equal("fix the bug", AgentText.BuildTitle("fix\nthe bug"));
        Assert.Equal(new string('a', 44) + "...", AgentText.BuildTitle(new string('a', 60)));
        Assert.Equal("abc...", AgentText.TruncateShort("abcdef", 3));
        Assert.Equal("abc", AgentText.TruncateShort("abc", 3));
        Assert.Equal("done", AgentText.StripPlanMarkers("[[PLAN_READY]]done[[PLAN_COMPLETE]]"));
    }

    public void Dispose() => _host.Dispose();
}
