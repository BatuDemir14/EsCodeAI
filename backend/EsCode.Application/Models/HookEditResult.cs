namespace EsCode.Application.Models;

/// <summary>The new text of a <c>hooks.json</c> after an edit, or why the edit was refused.</summary>
public sealed record HookEditResult(string? Text, string? Error, HookDefinition? Hook = null)
{
    public bool Ok => Error is null && Text is not null;

    public static HookEditResult Fail(string error) => new(null, error);
}
