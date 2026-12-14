using EsCode.Application.Models;
using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Llm;

/// <summary>A model that never starts answering is not a network problem on the user's side; the message must say so.</summary>
public sealed class NoResponseMessageTests
{
    [Fact]
    public void NoResponse_TellsTheUserTheModelDidNotStartAnswering_AndWhatToDo()
    {
        var text = LlmErrorPresenter.UserMessage(LlmErrorKind.NoResponse, attempts: 1);

        Assert.Contains("yanıt vermeye başlamadı", text, StringComparison.Ordinal);
        Assert.Contains("Başka bir model deneyin", text, StringComparison.Ordinal);
        Assert.Contains("Model Yanıtı Bekleme Süresi", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Bağlantınızı", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoResponse_IsNotRetried()
    {
        var error = new LlmApiException(LlmErrorKind.NoResponse, statusCode: null, "no first byte");

        Assert.False(error.IsRetryable);
    }
}
