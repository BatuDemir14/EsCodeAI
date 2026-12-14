using EsCode.Api.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Tests.Api;

/// <summary>The backend stops itself when the desktop app that started it is gone (issue #19).</summary>
public sealed class ParentProcessWatcherTests
{
    [Theory]
    [InlineData("1234", 1234)]
    [InlineData(" 42 ", 42)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("12abc", null)]
    public void ParsePid_AcceptsOnlyPositiveIntegers(string? value, int? expected)
        => Assert.Equal(expected, ParentProcessWatcher.ParsePid(value));

    [Fact]
    public async Task StopsTheHost_WhenTheParentExits()
    {
        var lifetime = new FakeLifetime();
        var alive = true;
        using var watcher = new ParentProcessWatcher(
            lifetime, NullLogger<ParentProcessWatcher>.Instance, 4242, _ => alive, TimeSpan.FromMilliseconds(20));

        await watcher.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.False(lifetime.StopRequested);

        alive = false;
        await lifetime.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(lifetime.StopRequested);
        await watcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task DoesNothing_WithoutAParent()
    {
        var lifetime = new FakeLifetime();
        var checks = 0;
        using var watcher = new ParentProcessWatcher(
            lifetime, NullLogger<ParentProcessWatcher>.Instance, null, _ => { checks++; return false; }, TimeSpan.FromMilliseconds(10));

        await watcher.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        await watcher.StopAsync(CancellationToken.None);

        Assert.Equal(0, checks);
        Assert.False(lifetime.StopRequested);
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool StopRequested { get; private set; }

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
            StopRequested = true;
            Stopped.TrySetResult();
        }
    }
}
