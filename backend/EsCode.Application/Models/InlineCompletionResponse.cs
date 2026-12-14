namespace EsCode.Application.Models;

/// <summary>
/// One suggestion to show as ghost text; empty when there is none. <see cref="Status"/> says why (one of
/// <see cref="InlineCompletionStatus"/>); it never carries provider error text, which is only logged.
/// </summary>
public sealed record InlineCompletionResponse(string Completion, string Status)
{
    public static InlineCompletionResponse Empty(string status) => new(string.Empty, status);
}
