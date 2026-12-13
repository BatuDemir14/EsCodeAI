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
    Network
}
