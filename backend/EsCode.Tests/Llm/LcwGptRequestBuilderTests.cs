using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Llm;

namespace EsCode.Tests.Llm;

/// <summary>How the EsCode conversation is flattened into the LCW GPT body (message + systemPrompt).</summary>
public sealed class LcwGptRequestBuilderTests
{
    [Theory]
    [InlineData("https://lcwgpt-test.lcwaikiki.com", "https://lcwgpt-test.lcwaikiki.com")]
    [InlineData("https://lcwgpt-test.lcwaikiki.com/", "https://lcwgpt-test.lcwaikiki.com")]
    [InlineData("  https://lcwgpt-test.lcwaikiki.com/v1  ", "https://lcwgpt-test.lcwaikiki.com")]
    [InlineData("https://lcwgpt-test.lcwaikiki.com/v1/", "https://lcwgpt-test.lcwaikiki.com")]
    [InlineData("https://lcwgpt-test.lcwaikiki.com/V1", "https://lcwgpt-test.lcwaikiki.com")]
    [InlineData("https://gw.test/proxy", "https://gw.test/proxy")]
    [InlineData(null, "")]
    public void ResolveApiRoot_DropsTrailingSlashAndV1(string? baseUrl, string expected)
    {
        Assert.Equal(expected, LcwGptRequestBuilder.ResolveApiRoot(baseUrl));
    }

    [Fact]
    public void SingleUserTurn_BecomesTheMessage_AndSystemPromptHasNoHistory()
    {
        var (system, message) = LcwGptRequestBuilder.SplitPrompt(
            [new LlmChatMessage("system", "You are EsCode."), new LlmChatMessage("user", "Merhaba")]);

        Assert.Equal("Merhaba", message);
        Assert.Equal("You are EsCode.", system);
        Assert.DoesNotContain(LcwGptRequestBuilder.HistoryHeading, system, StringComparison.Ordinal);
    }

    [Fact]
    public void MultiLineUserMessage_IsKeptVerbatim()
    {
        const string text = "Şu dosyayı düzelt:\n- satır 1\n- satır 2\n\n```cs\nvar x = 1;\n```";
        var (_, message) = LcwGptRequestBuilder.SplitPrompt([new LlmChatMessage("user", text)]);

        Assert.Equal(text, message);
    }

    [Fact]
    public void SystemMessages_AreMerged_InOrder()
    {
        var (system, _) = LcwGptRequestBuilder.SplitPrompt(
        [
            new LlmChatMessage("system", "Rule A"),
            new LlmChatMessage("system", "   "),
            new LlmChatMessage("user", "hi"),
            new LlmChatMessage("system", "Rule B")
        ]);

        Assert.Equal("Rule A\n\nRule B", system);
    }

    [Fact]
    public void MultiTurnHistory_GoesUnderConversationHistory_WithToolCallsAndToolResults()
    {
        var (system, message) = LcwGptRequestBuilder.SplitPrompt(
        [
            new LlmChatMessage("system", "Sys"),
            new LlmChatMessage("user", "Read notes.txt"),
            new LlmChatMessage("assistant", "Reading.", ToolCalls: [new LlmToolCall("c1", "read_file", "{\"path\":\"notes.txt\"}")]),
            new LlmChatMessage("tool", "hello world", ToolCallId: "c1", Name: "read_file"),
            new LlmChatMessage("assistant", "It says hello world."),
            new LlmChatMessage("user", "Thanks, now summarise")
        ]);

        Assert.Equal("Thanks, now summarise", message);
        Assert.StartsWith("Sys\n\n" + LcwGptRequestBuilder.HistoryHeading + "\n[user]: Read notes.txt", system, StringComparison.Ordinal);
        Assert.Contains("[assistant]: Reading.\n<tool_call>{\"name\":\"read_file\",\"arguments\":{\"path\":\"notes.txt\"}}</tool_call>", system, StringComparison.Ordinal);
        Assert.Contains("[tool:read_file]: hello world", system, StringComparison.Ordinal);
        Assert.Contains("[assistant]: It says hello world.", system, StringComparison.Ordinal);
        Assert.DoesNotContain("Thanks, now summarise", system, StringComparison.Ordinal);
        Assert.DoesNotContain(LcwGptRequestBuilder.LatestTurnHeading, system, StringComparison.Ordinal);
    }

    [Fact]
    public void LastTurnTool_IsShownAsLatestTurn_AndMessageAsksToContinue()
    {
        var (system, message) = LcwGptRequestBuilder.SplitPrompt(
        [
            new LlmChatMessage("user", "List files"),
            new LlmChatMessage("assistant", string.Empty, ToolCalls: [new LlmToolCall("c1", "list_dir", "not json")]),
            new LlmChatMessage("tool", "a.txt\nb.txt", ToolCallId: "c1", Name: "list_dir")
        ]);

        Assert.Equal(LcwGptRequestBuilder.ContinuationMessage, message);
        var history = system.IndexOf(LcwGptRequestBuilder.HistoryHeading, StringComparison.Ordinal);
        var latest = system.IndexOf(LcwGptRequestBuilder.LatestTurnHeading, StringComparison.Ordinal);
        Assert.Equal(0, history);
        Assert.True(latest > history);
        Assert.EndsWith(LcwGptRequestBuilder.LatestTurnHeading + "\n[tool:list_dir]: a.txt\nb.txt", system, StringComparison.Ordinal);
        Assert.Contains("<tool_call>{\"name\":\"list_dir\",\"arguments\":\"not json\"}</tool_call>", system, StringComparison.Ordinal);
    }

    [Fact]
    public void LastTurnAssistant_IsShownAsLatestTurn()
    {
        var (system, message) = LcwGptRequestBuilder.SplitPrompt(
            [new LlmChatMessage("user", "Go"), new LlmChatMessage("assistant", "Partial answer")]);

        Assert.Equal(LcwGptRequestBuilder.ContinuationMessage, message);
        Assert.EndsWith(LcwGptRequestBuilder.LatestTurnHeading + "\n[assistant]: Partial answer", system, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyLastUserTurn_IsTreatedAsContinuation()
    {
        var (_, message) = LcwGptRequestBuilder.SplitPrompt(
            [new LlmChatMessage("user", "First"), new LlmChatMessage("user", "  ")]);

        Assert.Equal(LcwGptRequestBuilder.ContinuationMessage, message);
    }

    [Fact]
    public void Body_HasExactlyTheGatewayFields()
    {
        var request = new LlmCompletionRequest(
            new LlmProviderConfig { Id = "lcw", Kind = LlmProviderKind.LcwGpt, BaseUrl = "https://lcw.test" },
            "sk_fake",
            "gemini-3-pro-preview",
            [new LlmChatMessage("system", "Sys"), new LlmChatMessage("user", "Selam")],
            null,
            Temperature: 0.4);

        var body = JsonElement.Parse(LcwGptRequestBuilder.BuildBody(request));

        Assert.Equal(
            ["message", "modelKey", "systemPrompt", "temperature"],
            body.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal("Selam", body.GetProperty("message").GetString());
        Assert.Equal("gemini-3-pro-preview", body.GetProperty("modelKey").GetString());
        Assert.Equal("Sys", body.GetProperty("systemPrompt").GetString());
        Assert.Equal(0.4, body.GetProperty("temperature").GetDouble());
    }
}
