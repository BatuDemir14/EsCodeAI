namespace EsCode.Application.Models;

/// <summary>Payload of the <c>error</c> SSE event: a short Turkish message for the user and the raw detail kept apart.</summary>
/// <param name="Kind">Name of the <see cref="LlmErrorKind"/> value.</param>
/// <param name="UserMessage">Short, user-facing text. Never contains provider JSON.</param>
/// <param name="Detail">Raw provider/transport text; the UI shows it collapsed under "Ayrıntı".</param>
public sealed record AgentErrorInfo(string Kind, string UserMessage, string Detail);
