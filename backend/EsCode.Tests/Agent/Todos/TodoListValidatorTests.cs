using EsCode.Application.Services.Agent.Todos;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent.Todos;

public sealed class TodoListValidatorTests
{
    private static string Item(string id, string content, string status) =>
        $"{{\"id\":\"{id}\",\"content\":\"{content}\",\"status\":\"{status}\"}}";

    private static string List(params string[] items) => $"{{\"todos\":[{string.Join(",", items)}]}}";

    [Fact]
    public void AValidList_IsAcceptedInOrder()
    {
        var result = TodoListValidator.Validate(List(
            Item("1", "Read the code", "completed"),
            Item("2", "Fix the bug", "in_progress"),
            Item("3", "Run the tests", "pending")));

        Assert.True(result.IsValid);
        Assert.Null(result.Error);
        Assert.Equal(["1", "2", "3"], result.Items.Select(i => i.Id).ToArray());
        Assert.Equal([TodoItem.Completed, TodoItem.InProgress, TodoItem.Pending], result.Items.Select(i => i.Status).ToArray());
    }

    [Fact]
    public void AnEmptyList_IsRejectedWithAnExplanation()
    {
        var result = TodoListValidator.Validate("{\"todos\":[]}");

        Assert.False(result.IsValid);
        Assert.Empty(result.Items);
        Assert.Contains("empty", result.Error);
        Assert.Contains("completed", result.Error);
    }

    [Fact]
    public void TwoItemsInProgress_AreRejectedAndNamed()
    {
        var result = TodoListValidator.Validate(List(
            Item("a", "One", "in_progress"),
            Item("b", "Two", "in_progress")));

        Assert.False(result.IsValid);
        Assert.Contains("only one step may be in progress", result.Error);
        Assert.Contains("a, b", result.Error);
        Assert.Contains("previous list is unchanged", result.Error);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("blocked")]
    [InlineData("")]
    public void AnUnknownStatus_IsRejected(string status)
    {
        var result = TodoListValidator.Validate(List(Item("1", "Step", status)));

        Assert.False(result.IsValid);
        Assert.Contains("unknown status", result.Error);
        Assert.Contains("pending, in_progress, completed", result.Error);
    }

    [Fact]
    public void AMissingStatus_IsRejected()
    {
        var result = TodoListValidator.Validate("{\"todos\":[{\"id\":\"1\",\"content\":\"Step\"}]}");

        Assert.False(result.IsValid);
        Assert.Contains("(missing)", result.Error);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"todos\":\"x\"}")]
    [InlineData("[]")]
    public void MalformedArguments_AreRejected(string json)
    {
        Assert.False(TodoListValidator.Validate(json).IsValid);
    }

    [Fact]
    public void DuplicateIds_AreRejected()
    {
        var result = TodoListValidator.Validate(List(Item("1", "A", "pending"), Item("1", "B", "pending")));

        Assert.False(result.IsValid);
        Assert.Contains("unique", result.Error);
    }

    [Fact]
    public void EmptyContent_AndMissingId_AreRejected()
    {
        Assert.False(TodoListValidator.Validate(List(Item("1", "   ", "pending"))).IsValid);
        Assert.False(TodoListValidator.Validate("{\"todos\":[{\"content\":\"x\",\"status\":\"pending\"}]}").IsValid);
    }

    [Fact]
    public void TooManyItems_AreRejected()
    {
        var items = Enumerable.Range(1, TodoListValidator.MaxItems + 1).Select(i => Item(i.ToString(), "Step", "pending")).ToArray();

        var result = TodoListValidator.Validate(List(items));

        Assert.False(result.IsValid);
        Assert.Contains($"at most {TodoListValidator.MaxItems}", result.Error);
    }

    [Fact]
    public void TooLongContent_IsRejected()
    {
        var result = TodoListValidator.Validate(List(Item("1", new string('x', TodoListValidator.MaxContentLength + 1), "pending")));

        Assert.False(result.IsValid);
        Assert.Contains($"{TodoListValidator.MaxContentLength} characters", result.Error);
    }

    [Fact]
    public void Content_IsCleanedToOneLine_NumericIds_AndStatusCase_AreAccepted()
    {
        var result = TodoListValidator.Validate(
            "{\"todos\":[{\"id\":7,\"content\":\"  first\\nsecond\\t\\u0007third  \",\"status\":\"In_Progress\"}]}");

        Assert.True(result.IsValid);
        Assert.Equal("7", result.Items[0].Id);
        Assert.Equal("first second third", result.Items[0].Content);
        Assert.Equal(TodoItem.InProgress, result.Items[0].Status);
    }
}
