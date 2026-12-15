using System.Text;
using System.Text.Json;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Todos;

/// <summary>
/// The contract of the <c>update_todos</c> tool: the model sends its whole to-do list every time
/// (<c>{"todos":[{"id","content","status"}]}</c>) and the list replaces the previous one. A list that breaks a
/// rule is rejected as a whole with a message that tells the model what to fix.
/// </summary>
public static class TodoListValidator
{
    public const string ToolName = "update_todos";

    /// <summary>Most items one list may hold.</summary>
    public const int MaxItems = 50;

    /// <summary>Most characters of one item's text (after trimming).</summary>
    public const int MaxContentLength = 300;

    /// <summary>Most characters of one item id.</summary>
    public const int MaxIdLength = 64;

    private static readonly string[] Statuses = [TodoItem.Pending, TodoItem.InProgress, TodoItem.Completed];

    public static TodoListValidation Validate(string? argumentsJson)
    {
        JsonElement root;
        try
        {
            root = JsonElement.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
        }
        catch (JsonException)
        {
            return Fail("arguments are not valid JSON. Send {\"todos\":[{\"id\":\"1\",\"content\":\"...\",\"status\":\"pending\"}]}.");
        }

        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("todos", out var todos) ||
            todos.ValueKind != JsonValueKind.Array)
        {
            return Fail("'todos' must be an array with the complete list of steps.");
        }

        int count = todos.GetArrayLength();
        if (count == 0)
        {
            return Fail("the list is empty. Send the complete list of steps; to finish, mark every step 'completed' instead of clearing the list.");
        }
        if (count > MaxItems)
        {
            return Fail($"the list has {count} items; at most {MaxItems} are allowed. Merge small steps.");
        }

        var items = new List<TodoItem>(count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (var element in todos.EnumerateArray())
        {
            index++;
            if (element.ValueKind != JsonValueKind.Object)
            {
                return Fail($"item {index} is not an object.");
            }

            var id = ReadId(element);
            if (id is null)
            {
                return Fail($"item {index} has no 'id'. Give every step a short unique id such as \"1\".");
            }
            if (id.Length > MaxIdLength)
            {
                return Fail($"the id of item {index} is longer than {MaxIdLength} characters.");
            }
            if (!ids.Add(id))
            {
                return Fail($"id '{id}' is used by more than one item; ids must be unique.");
            }

            var content = CleanContent(element.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString()
                : null);
            if (content.Length == 0)
            {
                return Fail($"item '{id}' has no 'content'.");
            }
            if (content.Length > MaxContentLength)
            {
                return Fail($"the content of item '{id}' is longer than {MaxContentLength} characters; keep each step short.");
            }

            var rawStatus = element.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String
                ? s.GetString()
                : null;
            var status = rawStatus?.Trim().ToLowerInvariant();
            if (status is null || Array.IndexOf(Statuses, status) < 0)
            {
                var shown = rawStatus is null ? "(missing)" : Truncate(rawStatus, 40);
                return Fail($"item '{id}' has unknown status '{shown}'. Use one of: {string.Join(", ", Statuses)}.");
            }

            items.Add(new TodoItem { Id = id, Content = content, Status = status });
        }

        var inProgress = items.Where(i => i.Status == TodoItem.InProgress).Select(i => i.Id).ToList();
        if (inProgress.Count > 1)
        {
            return Fail($"{inProgress.Count} items are 'in_progress' ({string.Join(", ", inProgress)}); only one step may be in progress at a time. Mark the others 'pending' or 'completed'.");
        }

        return new TodoListValidation(true, items, null);
    }

    private static TodoListValidation Fail(string reason) =>
        new(false, [], $"update_todos rejected: {reason} The previous list is unchanged.");

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private static string? ReadId(JsonElement element)
    {
        if (!element.TryGetProperty("id", out var id)) return null;
        var text = id.ValueKind switch
        {
            JsonValueKind.String => id.GetString(),
            JsonValueKind.Number => id.GetRawText(),
            _ => null
        };
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    /// <summary>One line of plain text: control characters and line breaks become spaces, runs of spaces collapse.</summary>
    private static string CleanContent(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(raw.Length);
        bool lastWasSpace = false;
        foreach (var ch in raw)
        {
            bool isSpace = char.IsWhiteSpace(ch) || char.IsControl(ch);
            if (isSpace)
            {
                if (!lastWasSpace) sb.Append(' ');
                lastWasSpace = true;
            }
            else
            {
                sb.Append(ch);
                lastWasSpace = false;
            }
        }
        return sb.ToString().Trim();
    }
}
