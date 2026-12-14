using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Todos;

/// <summary>Applies an executed <c>update_todos</c> call to the turn: the accepted list replaces the current one.</summary>
public static class TodoTurnUpdate
{
    public static bool IsTodoTool(string toolName) =>
        string.Equals(toolName, TodoListValidator.ToolName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the new list when the call changed it (the caller streams it as a <c>todos</c> event), or null
    /// for any other tool, a rejected call, or a list identical to the current one (whose tool result then
    /// tells the model to stop resending it).
    /// </summary>
    public static IReadOnlyList<TodoItem>? Apply(AgentTurnState state, LlmToolCall call, ToolExecutionRecord record)
    {
        if (!IsTodoTool(call.Name) || !record.Allowed || !record.Success) return null;

        var validation = TodoListValidator.Validate(call.ArgumentsJson);
        if (!validation.IsValid) return null;

        if (TodoListText.SameList(state.Todos, validation.Items))
        {
            record.ResultContent = TodoListText.DescribeAccepted(validation.Items, unchanged: true);
            return null;
        }

        state.Todos = validation.Items.ToList();
        state.TodosChanged = true;
        return state.Todos.ToList();
    }
}
