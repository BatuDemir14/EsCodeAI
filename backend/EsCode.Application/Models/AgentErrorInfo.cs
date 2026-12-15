namespace EsCode.Application.Models;

/// <summary>Payload of the <c>error</c> SSE event: a short Turkish message for the user and the raw detail kept apart.</summary>
/// <param name="Kind">Name of the <see cref="LlmErrorKind"/> value.</param>
/// <param name="UserMessage">Short, user-facing text. Never contains provider JSON.</param>
/// <param name="Detail">Raw provider/transport text; the UI shows it collapsed under "Ayrıntı".</param>
/// <param name="ProviderId">Provider of the failed call, when known (lets the UI offer "Listeyi yenile").</param>
/// <param name="ModelId">Model of the failed call, when known.</param>
public sealed record AgentErrorInfo(
    string Kind,
    string UserMessage,
    string Detail,
    string? ProviderId = null,
    string? ModelId = null);
