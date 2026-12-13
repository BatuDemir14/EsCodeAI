using EsCode.Application.Models;

namespace EsCode.Infrastructure.Llm;

/// <summary>
/// One step of <see cref="LlmHttpSender.SendAsync"/>: zero or more <see cref="Retry"/> notices, then exactly one
/// final step carrying either the successful <see cref="Response"/> or the <see cref="Error"/> to act on.
/// </summary>
internal sealed record LlmSendStep(
    HttpResponseMessage? Response = null,
    LlmApiException? Error = null,
    LlmRetryNotice? Retry = null);
