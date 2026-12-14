namespace EsCode.Application.Models;

/// <summary>Why a model provider call failed; drives the retry decision and the message shown to the user.</summary>
public enum LlmErrorKind
{
    Unknown,
    RateLimit,
    Overloaded,
    Auth,
    ContextTooLarge,
    BadRequest,
    Network,

    /// <summary>The provider does not know the model or no longer serves it (404 "model not found / not available").</summary>
    ModelUnavailable
}
