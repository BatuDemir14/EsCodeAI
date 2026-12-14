namespace EsCode.Application.Services.Completion;

/// <summary>Tunables of <see cref="InlineCompletionService"/>; tests shorten the time-out.</summary>
public sealed class InlineCompletionOptions
{
    /// <summary>Longest wait for the whole model answer; after it the suggestion is empty and the call is cancelled.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(3);
}
