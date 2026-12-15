using System.Text.Json.Serialization;
using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>Result of a fork; also the body of <c>POST /api/chat/sessions/{id}/fork</c>.</summary>
/// <param name="Session">The new session with its copied messages; null unless forked.</param>
/// <param name="Prompt">Text of the user message the fork starts at, for the composer (it is not copied).</param>
public sealed record ChatForkResult(
    [property: JsonConverter(typeof(JsonStringEnumConverter<ChatForkStatus>))] ChatForkStatus Status,
    ChatSession? Session = null,
    string? Prompt = null);
