namespace EsCode.Application.Models;

/// <summary>
/// Progress of a streamed graph question. <c>context</c> comes once, before the model is called, with the handle →
/// node id map (so the desktop can show file names in the text as it arrives), the provider and the model;
/// <c>delta</c> carries answer text; <c>done</c> carries the final <see cref="CodeGraphAskResponse"/>.
/// </summary>
public sealed record CodeGraphAskEvent(
    string Type,
    string? Text = null,
    IReadOnlyDictionary<string, string>? Handles = null,
    string? ProviderName = null,
    string? ModelId = null,
    CodeGraphAskResponse? Response = null)
{
    public const string Context = "context";
    public const string Delta = "delta";
    public const string Done = "done";
}
