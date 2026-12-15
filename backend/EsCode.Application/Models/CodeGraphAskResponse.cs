namespace EsCode.Application.Models;

/// <summary>
/// The result of a graph question. <paramref name="Status"/> is a <see cref="CodeGraphAskStatus"/> value; for
/// anything but <c>ok</c>, <paramref name="Message"/> says (in Turkish) what went wrong and what to do and
/// <paramref name="Answer"/> is null. <paramref name="Graph"/> is the graph the answer was built from, so the
/// view can show files it refers to that are not on screen yet.
/// </summary>
public sealed record CodeGraphAskResponse(
    string Status,
    string? Message,
    CodeGraphAnswer? Answer,
    CodeGraphResult? Graph,
    CodeGraphAskContextInfo? Context,
    string? ProviderId,
    string? ProviderName,
    string? ModelId)
{
    public static CodeGraphAskResponse Failure(string status, string message, CodeGraphResult? graph = null) =>
        new(status, message, null, graph, null, null, null, null);
}
