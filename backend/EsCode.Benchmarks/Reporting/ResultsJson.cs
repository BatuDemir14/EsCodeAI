using System.Text.Json;
using EsCode.Benchmarks.Definitions;

namespace EsCode.Benchmarks.Reporting;

/// <summary>Reads and writes <c>results.json</c>.</summary>
public static class ResultsJson
{
    public const string FileName = "results.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string Serialize(BenchmarkResults results) => JsonSerializer.Serialize(results, Options) + "\n";

    public static BenchmarkResults Parse(string json)
    {
        BenchmarkResults? results;
        try
        {
            results = JsonSerializer.Deserialize<BenchmarkResults>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new BenchmarkUsageException($"Not a benchmark results file: {ex.Message}");
        }

        if (results is null || results.SchemaVersion <= 0)
        {
            throw new BenchmarkUsageException("Not a benchmark results file: schemaVersion is missing.");
        }
        if (results.SchemaVersion > BenchmarkResults.CurrentSchemaVersion)
        {
            throw new BenchmarkUsageException(
                $"The results file has schema version {results.SchemaVersion}; this runner reads up to {BenchmarkResults.CurrentSchemaVersion}.");
        }

        return results;
    }

    public static BenchmarkResults Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new BenchmarkUsageException("The results file to compare with was not found.");
        }
        return Parse(File.ReadAllText(path));
    }
}
