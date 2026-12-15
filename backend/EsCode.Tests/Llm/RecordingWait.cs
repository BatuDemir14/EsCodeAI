namespace EsCode.Tests.Llm;

/// <summary>Stands in for the retry delay: records the requested waits and returns immediately.</summary>
public sealed class RecordingWait
{
    public List<TimeSpan> Delays { get; } = new();

    public Task WaitAsync(TimeSpan delay, CancellationToken ct)
    {
        Delays.Add(delay);
        return Task.CompletedTask;
    }
}
