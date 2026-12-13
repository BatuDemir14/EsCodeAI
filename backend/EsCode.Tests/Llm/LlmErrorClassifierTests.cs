using System.Net.Http.Headers;
using System.Net.Sockets;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Infrastructure.Llm;

namespace EsCode.Tests.Llm;

public sealed class LlmErrorClassifierTests
{
    private const string GeminiQuotaBody =
        "[{ \"error\": { \"code\": 429, \"message\": \"You exceeded your current quota. Please retry in 82.145387ms.\", \"status\": \"RESOURCE_EXHAUSTED\" } }]";

    [Theory]
    [InlineData(429, LlmErrorKind.RateLimit, true)]
    [InlineData(503, LlmErrorKind.Overloaded, true)]
    [InlineData(529, LlmErrorKind.Overloaded, true)]
    [InlineData(401, LlmErrorKind.Auth, false)]
    [InlineData(403, LlmErrorKind.Auth, false)]
    [InlineData(400, LlmErrorKind.BadRequest, false)]
    [InlineData(413, LlmErrorKind.ContextTooLarge, false)]
    [InlineData(500, LlmErrorKind.Unknown, false)]
    public void StatusCode_MapsToKind(int status, LlmErrorKind expected, bool retryable)
    {
        var error = LlmErrorClassifier.FromResponse(status, "{\"error\":\"x\"}");

        Assert.Equal(expected, error.Kind);
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(retryable, error.IsRetryable);
        Assert.Equal("{\"error\":\"x\"}", error.ProviderMessage);
        Assert.Equal($"LLM API Error ({status}): {{\"error\":\"x\"}}", error.Message);
    }

    [Fact]
    public void BadRequestAboutContextLength_IsContextTooLarge()
    {
        var error = LlmErrorClassifier.FromResponse(400, "{\"error\":{\"code\":\"context_length_exceeded\"}}");
        Assert.Equal(LlmErrorKind.ContextTooLarge, error.Kind);
        Assert.False(error.IsRetryable);
    }

    [Fact]
    public void ConnectionRefused_IsNetwork()
    {
        var refused = new HttpRequestException(
            "Connection refused (127.0.0.1:1234)",
            new SocketException((int)SocketError.ConnectionRefused));

        Assert.True(LlmErrorClassifier.IsTransportFailure(refused));
        var error = LlmErrorClassifier.FromTransportFailure(refused);

        Assert.Equal(LlmErrorKind.Network, error.Kind);
        Assert.Null(error.StatusCode);
        Assert.True(error.IsRetryable);
        Assert.Contains("Connection refused", error.ProviderMessage);
        Assert.Same(refused, error.InnerException);
    }

    [Fact]
    public void RetryAfterHeader_IsReadAsSecondsOrDate()
    {
        var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromSeconds(7),
            LlmErrorClassifier.ReadRetryAfterHeader(new RetryConditionHeaderValue(TimeSpan.FromSeconds(7)), now));
        Assert.Equal(TimeSpan.FromSeconds(20),
            LlmErrorClassifier.ReadRetryAfterHeader(new RetryConditionHeaderValue(now.AddSeconds(20)), now));
        Assert.Equal(TimeSpan.Zero,
            LlmErrorClassifier.ReadRetryAfterHeader(new RetryConditionHeaderValue(now.AddSeconds(-5)), now));
        Assert.Null(LlmErrorClassifier.ReadRetryAfterHeader(null, now));
    }

    [Fact]
    public void RetryAfterHeader_WinsOverBodyDelay()
    {
        var error = LlmErrorClassifier.FromResponse(429, GeminiQuotaBody, TimeSpan.FromSeconds(9));
        Assert.Equal(TimeSpan.FromSeconds(9), error.RetryAfter);
    }

    [Theory]
    [InlineData("{\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.RetryInfo\",\"retryDelay\":\"34s\"}]}", 34000)]
    [InlineData("{\"retryDelay\": \"1.5s\"}", 1500)]
    [InlineData("Please retry in 82.145387ms.", 82.145387)]
    [InlineData("Quota exceeded. Please retry in 34.07s.", 34070)]
    public void BodyDelay_IsParsed(string body, double expectedMs)
    {
        var delay = LlmErrorClassifier.ParseRetryDelay(body);
        Assert.NotNull(delay);
        Assert.Equal(expectedMs, delay!.Value.TotalMilliseconds, 3);
    }

    [Fact]
    public void BodyWithoutDelay_GivesNull()
    {
        Assert.Null(LlmErrorClassifier.ParseRetryDelay("{\"error\":\"overloaded\"}"));
        Assert.Null(LlmErrorClassifier.ParseRetryDelay(null));
        Assert.Null(LlmErrorClassifier.FromResponse(503, "busy").RetryAfter);
        Assert.Equal(82.145387, LlmErrorClassifier.FromResponse(429, GeminiQuotaBody).RetryAfter!.Value.TotalMilliseconds, 3);
    }

    [Theory]
    [InlineData(1, null, 1)]
    [InlineData(2, null, 2)]
    [InlineData(3, null, 4)]
    [InlineData(4, null, 8)]
    [InlineData(9, null, 30)] // capped
    [InlineData(1, 0.082, 1)] // a shorter provider hint never shortens the backoff step
    [InlineData(1, 12.0, 12)] // a longer provider hint is honoured
    [InlineData(2, 300.0, 30)] // ...up to the cap
    public void RetryPolicy_BacksOffExponentially_AndHonoursProviderDelay(int failedAttempt, double? retryAfterSeconds, double expectedSeconds)
    {
        var retryAfter = retryAfterSeconds.HasValue ? TimeSpan.FromSeconds(retryAfterSeconds.Value) : (TimeSpan?)null;
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), LlmRetryPolicy.DelayFor(failedAttempt, retryAfter));
    }

    [Fact]
    public void Presenter_GivesShortTurkishMessage_AndKeepsRawBodyInDetailOnly()
    {
        var exhausted = LlmErrorClassifier.FromResponse(429, GeminiQuotaBody).WithAttempts(4);

        var info = LlmErrorPresenter.FromException(exhausted);

        Assert.Equal("RateLimit", info.Kind);
        Assert.Equal("Model sağlayıcısının istek limiti doldu. 4 kez denendi.", info.UserMessage);
        Assert.DoesNotContain("{", info.UserMessage);
        Assert.Contains("RESOURCE_EXHAUSTED", info.Detail);

        var unknown = LlmErrorPresenter.FromException(new InvalidOperationException("boom"));
        Assert.Equal("Unknown", unknown.Kind);
        Assert.Equal("boom", unknown.Detail);
        Assert.DoesNotContain("boom", unknown.UserMessage);
    }
}
