using EsCode.Application.Interfaces;
using EsCode.Application.Services.Agent;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Customization;

/// <summary>The IDE features map in the system prompt, and a project SKILL.md activated by its slash name.</summary>
public sealed class IdeFeaturesPromptTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task WritingModes_GetTheIdeFeaturesMap_InTheStablePrefix_ReadOnlyModesDoNot()
    {
        var assembler = _host.Get<IContextAssembler>();
        var modes = _host.Get<IModePolicyService>();

        var agent = await assembler.BuildSystemPromptPartsAsync(await modes.GetModeAsync("agent"), _host.Workspace, "hi");
        var ask = await assembler.BuildSystemPromptPartsAsync(await modes.GetModeAsync("ask"), _host.Workspace, "hi");

        Assert.Contains("## EsCode IDE features", agent.Stable, StringComparison.Ordinal);
        Assert.Contains(".escode/skills/<command>/SKILL.md", agent.Stable, StringComparison.Ordinal);
        Assert.DoesNotContain(IdeFeaturesPromptSection.Text.Trim(), ask.Full, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProjectSkillMd_IsActivatedBySlashName_WithoutItsFrontMatter()
    {
        _host.WriteFile(".escode/skills/release/SKILL.md", "---\nname: release\ndescription: Cut a release.\n---\n\nUNIQUE-RELEASE-STEPS");
        var assembler = _host.Get<IContextAssembler>();
        var mode = await _host.Get<IModePolicyService>().GetModeAsync("agent");

        var parts = await assembler.BuildSystemPromptPartsAsync(mode, _host.Workspace, "/release v2");

        Assert.Contains("UNIQUE-RELEASE-STEPS", parts.PerTurn, StringComparison.Ordinal);
        Assert.DoesNotContain("description: Cut a release.", parts.PerTurn, StringComparison.Ordinal);
    }
}
