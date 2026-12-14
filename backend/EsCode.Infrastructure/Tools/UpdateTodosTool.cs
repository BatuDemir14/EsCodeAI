using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Todos;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools;

/// <summary>
/// The agent's to-do list. Pure bookkeeping: it reads and writes no files and runs nothing, so it needs no
/// permission and is offered in every mode. The turn loop (not this tool) stores the accepted list, streams it
/// as a <c>todos</c> event and keeps it out of the loop guard's progress accounting.
/// </summary>
public sealed class UpdateTodosTool : IToolHandler
{
    public string Name => TodoListValidator.ToolName;

    public string Description =>
        "Create or update your to-do list for the current task. Send the COMPLETE list every time; it replaces the previous one. " +
        "Each item: id (short, unique), content (one short line), status (pending | in_progress | completed). " +
        "At most one item may be in_progress. Use it for tasks with more than 3 steps: create the list first, " +
        "mark a step in_progress when you start it and completed as soon as it is done. Do not resend an unchanged list.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.None;

    /// <summary>Two updates in one round must apply in order, so they never run in parallel.</summary>
    public bool IsConcurrencySafe => false;

    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            todos = new
            {
                type = "array",
                maxItems = TodoListValidator.MaxItems,
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        id = new { type = "string" },
                        content = new { type = "string", maxLength = TodoListValidator.MaxContentLength },
                        status = new { type = "string", @enum = new[] { TodoItem.Pending, TodoItem.InProgress, TodoItem.Completed } }
                    },
                    required = new[] { "id", "content", "status" }
                }
            }
        },
        required = new[] { "todos" }
    };

    public Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var validation = TodoListValidator.Validate(argumentsJson);
        return Task.FromResult(validation.IsValid
            ? new ToolExecutionResult(true, true, TodoListText.DescribeAccepted(validation.Items, unchanged: false))
            : new ToolExecutionResult(true, false, validation.Error!));
    }
}
