namespace EsCode.Benchmarks;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        // The key (and every other secret-looking variable) is captured before the environment is scrubbed,
        // so the agent's terminal commands cannot read it.
        var captured = new Dictionary<string, string?>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            captured[entry.Key.ToString() ?? string.Empty] = entry.Value?.ToString();
        }
        BenchmarkCli.HardenProcess();

        try
        {
            var cli = new BenchmarkCli(
                Console.Out,
                name => captured.TryGetValue(name, out var value) ? value : null,
                name => Environment.SetEnvironmentVariable(name, null));
            return await cli.RunAsync(args, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Console.Out.WriteLine("Cancelled.");
            return BenchmarkCli.ExitUsage;
        }
    }
}
