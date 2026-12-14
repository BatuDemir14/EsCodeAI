using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>Everything a test needs to judge one finished chat turn.</summary>
public sealed record TurnRun(
    string SessionId,
    List<AgentStreamEvent> Events,
    List<string> Trace,
    ChatSession? Session,
    AgentJob? Job,
    int LlmCalls,
    Exception? Failure)
{
    /// <summary>Events that end a turn for the client: <c>done</c> or <c>error</c>.</summary>
    public List<AgentStreamEvent> TerminalEvents => Events.Where(e => e.Type is "done" or "error").ToList();

    public string Text => string.Concat(Events.Where(e => e.Type == "delta").Select(e => e.Text));

    /// <summary>
    /// The events in order, each described when it arrived (a <c>subagent</c> event carries the live job, so
    /// its status has to be read at that moment).
    /// </summary>
    public string Sequence => string.Join(" ", Trace);

    public string Roles => string.Join(",", Session?.Messages.Select(m => m.Role) ?? []);

    public AgentTaskStatus? JobStatus => Job?.Status;

    public List<ToolExecutionRecord> ToolResults =>
        Events.Where(e => e.Type == "tool_result").Select(e => e.Tool!).ToList();

    public string? StopReason => Events.LastOrDefault(e => e.Type == "done")?.StopReason;

    public string? LastAssistantContent => Session?.Messages.LastOrDefault(m => m.Role == "assistant")?.Content;

    public static string Describe(AgentStreamEvent evt) => evt.Type switch
    {
        "tool_start" => $"tool_start:{evt.Tool!.ToolName}",
        "tool_result" => $"tool_result:{evt.Tool!.ToolName}:{(evt.Tool.Success ? "ok" : evt.Tool.Allowed ? "fail" : "denied")}",
        "subagent" => $"subagent:{evt.SubAgent!.Status}",
        _ => evt.Type
    };
}
