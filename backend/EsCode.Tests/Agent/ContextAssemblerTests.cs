using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent;

public sealed class ContextAssemblerTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    [Fact]
    public async Task SystemPrompt_ContainsModeInstructions_WorkspaceHeader_AndEnabledRulesOnly()
    {
        var rules = _host.Get<IRulesSkillsService>();
        await rules.SaveRuleAsync(new CustomRule { Name = "Naming", Content = "Use PascalCase for types.", IsEnabled = true });
        await rules.SaveRuleAsync(new CustomRule { Name = "Hidden", Content = "SHOULD-NOT-APPEAR", IsEnabled = false });
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");

        var prompt = await _host.Get<IContextAssembler>().BuildSystemPromptAsync(mode, _host.Workspace, "fix the bug");

        Assert.StartsWith(mode.SystemPrompt.Trim(), prompt);
        Assert.Contains($"Active Workspace Root: {_host.Workspace}", prompt);
        Assert.Contains($"Current Mode: {mode.Name} (agent)", prompt);
        Assert.Contains("## Active Coding Rules", prompt);
        Assert.Contains("Use PascalCase for types.", prompt);
        Assert.DoesNotContain("SHOULD-NOT-APPEAR", prompt);
    }

    [Fact]
    public async Task SystemPrompt_IncludesASkill_OnlyWhenItsSlashCommandIsInvoked()
    {
        await _host.Get<IRulesSkillsService>().SaveSkillAsync(new AgentSkill
        {
            Name = "Release Notes",
            SlashCommand = "relnotes",
            InstructionsMarkdown = "WRITE-RELEASE-NOTES-INSTRUCTIONS",
            IsEnabled = true
        });
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("ask");
        var assembler = _host.Get<IContextAssembler>();

        var withSkill = await assembler.BuildSystemPromptAsync(mode, _host.Workspace, "please /relnotes for v2");
        var withoutSkill = await assembler.BuildSystemPromptAsync(mode, _host.Workspace, "what changed in v2?");

        Assert.Contains("### /relnotes - Release Notes", withSkill);
        Assert.Contains("WRITE-RELEASE-NOTES-INSTRUCTIONS", withSkill);
        Assert.DoesNotContain("WRITE-RELEASE-NOTES-INSTRUCTIONS", withoutSkill);
        Assert.Contains("(No workspace folder opened yet)", await assembler.BuildSystemPromptAsync(mode, string.Empty, "hi"));
    }

    [Fact]
    public async Task PlanningDiscovery_ListsWorkspaceFiles_AndQuotesReferenceFiles()
    {
        _host.WriteFile("README.md", "# Demo project\nUNIQUE-README-LINE");
        _host.WriteFile("src/main.ts", "export const main = 1;");

        var context = await _host.Get<IContextAssembler>().BuildPlanningDiscoveryContextAsync(_host.Workspace, "Add a settings page", 3000);

        Assert.Contains("### Workspace inventory", context);
        Assert.Contains("- README.md", context);
        Assert.Contains("- src/main.ts", context);
        Assert.Contains("### Reference file: README.md", context);
        Assert.Contains("UNIQUE-README-LINE", context);
    }

    [Fact]
    public async Task PlanningDiscovery_IsEmpty_WithoutWorkspaceOrBudget()
    {
        var assembler = _host.Get<IContextAssembler>();

        Assert.Equal(string.Empty, await assembler.BuildPlanningDiscoveryContextAsync(string.Empty, "plan", 3000));
        Assert.Equal(string.Empty, await assembler.BuildPlanningDiscoveryContextAsync(_host.Workspace, "plan", 299));
        Assert.Equal(string.Empty, await assembler.BuildPlanningDiscoveryContextAsync(Path.Combine(_host.Workspace, "missing"), "plan", 3000));
    }

    [Fact]
    public async Task WorkspaceContext_InPlanMode_AddsDiscovery_ButNotInAgentMode()
    {
        _host.WriteFile("package.json", "{\"name\":\"discovery-marker\"}");

        var planState = await _host.CreateStateAsync("plan", "Design a dashboard");
        var agentState = await _host.CreateStateAsync("agent", "Design a dashboard");

        Assert.Contains("### Workspace inventory", planState.EnrichedContext);
        Assert.Contains("discovery-marker", planState.EnrichedContext);
        Assert.DoesNotContain("### Workspace inventory", agentState.EnrichedContext);
        Assert.True(planState.ContextBuildMs >= 0);
    }

    public void Dispose() => _host.Dispose();
}
