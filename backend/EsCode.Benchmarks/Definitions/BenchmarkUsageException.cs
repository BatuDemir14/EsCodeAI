namespace EsCode.Benchmarks.Definitions;

/// <summary>A problem with the command line, the configuration or the task set; reported to the user without a stack trace.</summary>
public sealed class BenchmarkUsageException : Exception
{
    public BenchmarkUsageException(string message)
        : base(message)
    {
    }

    public BenchmarkUsageException()
    {
    }

    public BenchmarkUsageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
