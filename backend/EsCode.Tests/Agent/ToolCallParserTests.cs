using EsCode.Application.Models;
using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Agent;

public sealed class ToolCallParserTests
{
    private readonly ToolCallParser _parser = new();

    [Fact]
    public void NativeToolCalls_AreReturnedAsIs_AndTextProtocolIsIgnored()
    {
        var native = new List<LlmToolCall> { new("id1", "read_file", "{\"path\":\"a.txt\"}") };

        var calls = _parser.ResolveToolCalls(native, "<tool_call>{\"name\":\"write_file\",\"arguments\":{}}</tool_call>");

        var call = Assert.Single(calls);
        Assert.Equal("id1", call.Id);
        Assert.Equal("read_file", call.Name);
        Assert.Equal("{\"path\":\"a.txt\"}", call.ArgumentsJson);
    }

    [Fact]
    public void TextProtocol_IsParsed_WhenThereAreNoNativeCalls()
    {
        var content = "Let me look.\n<tool_call>\n{\"name\": \"read_file\", \"arguments\": {\"path\": \"notes.txt\"}}\n</tool_call>\n" +
                      "<TOOL_CALL>{\"name\":\"list_directory\",\"arguments\":\"{\\\"path\\\":\\\".\\\"}\"}</TOOL_CALL>";

        var calls = _parser.ResolveToolCalls(new List<LlmToolCall>(), content);

        Assert.Equal(2, calls.Count);
        Assert.Equal("read_file", calls[0].Name);
        Assert.Equal("{\"path\": \"notes.txt\"}", calls[0].ArgumentsJson);
        Assert.Equal("list_directory", calls[1].Name);
        Assert.Equal("{\"path\":\".\"}", calls[1].ArgumentsJson); // string-encoded arguments are unwrapped
        Assert.All(calls, c => Assert.Equal(12, c.Id.Length));
        Assert.NotEqual(calls[0].Id, calls[1].Id);
    }

    [Fact]
    public void BrokenJson_IsSkipped_WithoutThrowing_AndValidBlocksStillParse()
    {
        var content = "<tool_call>{\"name\": \"read_file\", \"arguments\": {\"path\": }</tool_call>" +
                      "<tool_call>{\"arguments\": {\"path\": \"x\"}}</tool_call>" +
                      "<tool_call>{\"name\": \"\", \"arguments\": {}}</tool_call>" +
                      "<tool_call>{\"name\": \"search_code\"}</tool_call>";

        var calls = _parser.ParseTextProtocol(content);

        var call = Assert.Single(calls);
        Assert.Equal("search_code", call.Name);
        Assert.Equal("{}", call.ArgumentsJson);
    }

    [Fact]
    public async Task UnknownToolName_IsParsed_ThenRejectedByTheBroker()
    {
        var calls = _parser.ParseTextProtocol("<tool_call>{\"name\": \"format_hard_drive\", \"arguments\": {\"drive\": \"C\"}}</tool_call>");
        var call = Assert.Single(calls);
        Assert.Equal("format_hard_drive", call.Name);

        using var host = new AgentTestHost();
        var state = await host.CreateStateAsync();
        var (record, diffs) = await host.Get<EsCode.Application.Interfaces.IToolLoopRunner>().ExecuteToolAsync(
            call, new ToolExecutionContext(state.Workspace, state.Mode, state.Settings, state.Session.Id), false, null);

        Assert.False(record.Allowed);
        Assert.False(record.Success);
        Assert.Contains("Unknown tool 'format_hard_drive'", record.ResultContent);
        Assert.Empty(diffs);
    }

    [Fact]
    public void EmptyContent_And_PlainText_YieldNoCalls()
    {
        Assert.Empty(_parser.ResolveToolCalls(new List<LlmToolCall>(), string.Empty));
        Assert.Empty(_parser.ResolveToolCalls(new List<LlmToolCall>(), "Just an answer, no tools."));
    }

    [Fact]
    public void ContainsSubstantialCodeFence_NeedsFiveLinesOrALongUnclosedFence()
    {
        Assert.False(_parser.ContainsSubstantialCodeFence("Use `npm install`."));
        Assert.False(_parser.ContainsSubstantialCodeFence("```js\nconst a = 1;\n```"));
        Assert.True(_parser.ContainsSubstantialCodeFence("```js\n1\n2\n3\n4\n5\n```"));
        Assert.True(_parser.ContainsSubstantialCodeFence("```js\n" + new string('x', 230)));
    }

    [Fact]
    public void ExtractCodeBlock_ReturnsFencedCodeAndTrailingExplanation()
    {
        var (code, explanation) = _parser.ExtractCodeBlock("```ts\nconst a = 2;\n```\nRenamed the value.");
        Assert.Equal("const a = 2;", code);
        Assert.Equal("Renamed the value.", explanation);

        var (rawCode, rawExplanation) = _parser.ExtractCodeBlock("const b = 3;");
        Assert.Equal("const b = 3;", rawCode);
        Assert.Equal("Applied inline edit.", rawExplanation);
    }
}
