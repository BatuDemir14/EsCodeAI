using EsCode.Application.Models;

namespace EsCode.Application.Interfaces;

/// <summary>Ghost-text code completion at the editor cursor.</summary>
public interface IInlineCompletionService
{
    /// <summary>
    /// Returns one cleaned suggestion, or an empty one with the reason. Provider failures and time-outs never
    /// throw; cancelling <paramref name="ct"/> cancels the model call and throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<InlineCompletionResponse> CompleteAsync(InlineCompletionRequest request, CancellationToken ct = default);

    InlineCompletionUsage GetUsage();
}
