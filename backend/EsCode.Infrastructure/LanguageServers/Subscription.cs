namespace EsCode.Infrastructure.LanguageServers;

/// <summary>Runs an action once when disposed.</summary>
internal sealed class Subscription(Action onDispose) : IDisposable
{
    private Action? _onDispose = onDispose;

    public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
}
