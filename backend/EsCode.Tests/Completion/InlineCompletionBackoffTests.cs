using EsCode.Application.Services.Completion;

namespace EsCode.Tests.Completion;

public sealed class InlineCompletionBackoffTests
{
    [Fact]
    public void Failures_DoubleTheWait_UpToTheCap_AndSuccessResets()
    {
        var clock = new ManualTimeProvider();
        var backoff = new InlineCompletionBackoff(clock);

        Assert.False(backoff.IsBackingOff);
        Assert.Equal(TimeSpan.FromSeconds(2), backoff.RecordFailure());
        Assert.True(backoff.IsBackingOff);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(backoff.IsBackingOff);

        Assert.Equal(TimeSpan.FromSeconds(4), backoff.RecordFailure());
        Assert.Equal(TimeSpan.FromSeconds(8), backoff.RecordFailure());
        for (int i = 0; i < 10; i++) backoff.RecordFailure();
        Assert.Equal(InlineCompletionBackoff.MaxDelay, backoff.RecordFailure());

        backoff.RecordSuccess();
        Assert.False(backoff.IsBackingOff);
        Assert.Equal(0, backoff.ConsecutiveFailures);
        Assert.Equal(TimeSpan.FromSeconds(2), backoff.RecordFailure());
    }

    [Fact]
    public void ProviderRetryAfter_IsHonoured_ButCapped()
    {
        var backoff = new InlineCompletionBackoff(new ManualTimeProvider());
        Assert.Equal(TimeSpan.FromSeconds(20), backoff.RecordFailure(TimeSpan.FromSeconds(20)));
        Assert.Equal(InlineCompletionBackoff.MaxDelay, backoff.RecordFailure(TimeSpan.FromMinutes(10)));
    }
}
