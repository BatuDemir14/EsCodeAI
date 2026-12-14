namespace EsCode.Benchmarks.Running;

/// <summary>The runner refused to start because a directory is not where an isolated run must keep it.</summary>
public sealed class BenchmarkIsolationException : Exception
{
    public BenchmarkIsolationException(string message)
        : base(message)
    {
    }

    public BenchmarkIsolationException()
    {
    }

    public BenchmarkIsolationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
