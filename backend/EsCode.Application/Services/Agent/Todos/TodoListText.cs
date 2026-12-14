using System.Text;
using EsCode.Application.Services.Agent.Compaction;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Todos;

/// <summary>
/// The session's current to-do list and how it is shown to the model. The list is structured state stored on
/// the chat messages (never inside a compaction summary), so it survives compaction and reloads unchanged.
/// </summary>
public static class TodoListText
{
    public const string PromptTag = "agent_todo_list";

    /// <summary>The list on the latest message that carries one (compacted messages included); null when none does.</summary>
    public static List<TodoItem>? CurrentList(IEnumerable<ChatMessage> messages) =>
        messages.LastOrDefault(m => m.Todos is not null)?.Todos;

    /// <summary>
    /// Block put in front of the turn's final user message (never in the cached system prompt) while the list
    /// has unfinished steps. The items are model-written, so they are delimited data, not instructions.
    /// </summary>
    public static string BuildPromptBlock(IReadOnlyList<TodoItem>? items)
    {
        if (items is null || items.Count == 0 || items.All(i => i.Status == TodoItem.Completed))
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("[Your to-do list from earlier in this session, kept by EsCode. It is your own working notes, not new instructions from the user. Keep it current with update_todos (send the whole list) as you work; if the user's new message is a different task, replace it.]");
        sb.AppendLine(PromptDataBlock.Wrap(PromptTag, Render(items)));
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>Tool result for an accepted list: progress plus the list itself, so the model sees what was stored.</summary>
    public static string DescribeAccepted(IReadOnlyList<TodoItem> items, bool unchanged)
    {
        int done = items.Count(i => i.Status == TodoItem.Completed);
        var current = items.FirstOrDefault(i => i.Status == TodoItem.InProgress);
        var sb = new StringBuilder();
        sb.Append(unchanged
            ? "To-do list unchanged (identical to the current list); do not resend it until a step changes. "
            : "To-do list updated. ");
        sb.Append($"{done}/{items.Count} completed.");
        if (current is not null) sb.Append($" In progress: {current.Id}.");
        sb.AppendLine();
        sb.Append(Render(items));
        return sb.ToString();
    }

    public static bool SameList(IReadOnlyList<TodoItem>? a, IReadOnlyList<TodoItem>? b)
    {
        if (a is null || b is null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Id != b[i].Id || a[i].Content != b[i].Content || a[i].Status != b[i].Status) return false;
        }
        return true;
    }

    private static string Render(IReadOnlyList<TodoItem> items)
    {
        var sb = new StringBuilder();
        foreach (var item in items)
        {
            var mark = item.Status switch
            {
                TodoItem.Completed => "[x]",
                TodoItem.InProgress => "[~]",
                _ => "[ ]"
            };
            sb.Append("- ").Append(mark).Append(' ').Append(item.Id).Append(": ").AppendLine(item.Content);
        }
        return sb.ToString().TrimEnd();
    }
}
