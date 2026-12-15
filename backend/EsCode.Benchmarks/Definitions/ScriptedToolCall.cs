using System.Text.Json;

namespace EsCode.Benchmarks.Definitions;

/// <summary>One tool call of a scripted model response.</summary>
public sealed record ScriptedToolCall
{
    public required string Tool { get; init; }

    /// <summary>
    /// The arguments object. A value of the form <c>{ "$file": "files/x.js" }</c> is replaced by the text of that
    /// file (relative to the task's <c>scripted</c> folder); <c>{{n}}</c>, <c>{{python}}</c> and <c>{{node}}</c>
    /// in strings are replaced by the model call number and the detected toolchain commands.
    /// </summary>
    public JsonElement Args { get; init; }
}
