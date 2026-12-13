using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Tests.Agent;

/// <summary>Inline edit and commit message generation, exercised through the public orchestrator API they back.</summary>
public sealed class QuickActionServiceTests : IDisposable
{
    private readonly AgentTestHost _host = new();
    private IAgentOrchestrator Orchestrator => _host.Get<IAgentOrchestrator>();

    [Fact]
    public async Task InlineEdit_ReturnsFencedCodeAndExplanation()
    {
        _host.Llm.EnqueueText("```ts\nconst total = a + b;\n```\nFixed the operator.");

        var response = await Orchestrator.RunInlineEditAsync(
            new InlineEditRequest(_host.Workspace, "calc.ts", "const total = a - b;", "// whole file", "fix the bug", "local-lmstudio", "mock-model"));

        Assert.True(response.Success);
        Assert.Equal("const total = a + b;", response.ReplacementCode);
        Assert.Equal("Fixed the operator.", response.Explanation);
        var request = Assert.Single(_host.Llm.Requests);
        Assert.Null(request.Tools);
        Assert.Contains("const total = a - b;", request.Messages[^1].Content);
        Assert.Contains("fix the bug", request.Messages[^1].Content);
    }

    [Fact]
    public async Task InlineEdit_WithoutAFence_UsesTheWholeAnswerAsCode()
    {
        _host.Llm.EnqueueText("const total = a + b;");

        var response = await Orchestrator.RunInlineEditAsync(
            new InlineEditRequest(_host.Workspace, "calc.ts", "const total = a - b;", "// whole file", "fix", "local-lmstudio", "mock-model"));

        Assert.True(response.Success);
        Assert.Equal("const total = a + b;", response.ReplacementCode);
        Assert.Equal("Applied inline edit.", response.Explanation);
    }

    [Fact]
    public async Task InlineEdit_OnProviderFailure_KeepsTheOriginalSelection_AndReportsTheError()
    {
        _host.Llm.EnqueueFailure(new HttpRequestException("LLM unreachable"));

        var response = await Orchestrator.RunInlineEditAsync(
            new InlineEditRequest(_host.Workspace, "calc.ts", "const total = a - b;", "// whole file", "fix", "local-lmstudio", "mock-model"));

        Assert.False(response.Success);
        Assert.Equal("const total = a - b;", response.ReplacementCode);
        Assert.Equal("LLM unreachable", response.Error);
    }

    public void Dispose() => _host.Dispose();
}
