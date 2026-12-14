using System.Text.Json;
using System.Text.RegularExpressions;

namespace EsCode.Benchmarks.Definitions;

/// <summary>Reads the task set from disk: one folder per task with a <c>task.json</c>.</summary>
public static partial class BenchmarkTaskLoader
{
    public const string TaskFileName = "task.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly string[] KnownToolchains = ["node", "python"];

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{1,48}\z")]
    private static partial Regex ValidId();

    /// <summary>The rule for task ids and scenario names: <c>^[a-z0-9][a-z0-9-]{1,48}$</c>.</summary>
    public static bool IsValidName(string? name) => name is not null && ValidId().IsMatch(name);

    /// <summary>The task set shipped next to the runner.</summary>
    public static string DefaultSuiteDirectory => Path.Combine(AppContext.BaseDirectory, "Suite");

    /// <summary>All tasks below <paramref name="suiteDirectory"/>, ordered by id.</summary>
    public static IReadOnlyList<BenchmarkTask> LoadAll(string suiteDirectory)
    {
        if (!Directory.Exists(suiteDirectory))
        {
            throw new BenchmarkUsageException($"Task directory not found: {suiteDirectory}");
        }

        var tasks = Directory.EnumerateDirectories(suiteDirectory)
            .Where(dir => File.Exists(Path.Combine(dir, TaskFileName)))
            .Select(Load)
            .OrderBy(t => t.Id, StringComparer.Ordinal)
            .ToList();

        var duplicate = tasks.GroupBy(t => t.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new BenchmarkUsageException($"Duplicate task id '{duplicate.Key}'.");
        }

        return tasks;
    }

    public static BenchmarkTask Load(string taskDirectory)
    {
        var file = Path.Combine(taskDirectory, TaskFileName);
        BenchmarkTask? task;
        try
        {
            task = JsonSerializer.Deserialize<BenchmarkTask>(File.ReadAllText(file), Json);
        }
        catch (JsonException ex)
        {
            throw new BenchmarkUsageException($"Invalid {TaskFileName} in '{Path.GetFileName(taskDirectory)}': {ex.Message}");
        }

        task = (task ?? throw new BenchmarkUsageException($"Empty {TaskFileName} in '{Path.GetFileName(taskDirectory)}'."))
            with
        { Directory = Path.GetFullPath(taskDirectory) };
        Validate(task);
        return task;
    }

    /// <summary>The scripted scenarios of a task, <c>solve</c> first.</summary>
    public static IReadOnlyList<ScriptedScenario> LoadScenarios(BenchmarkTask task)
    {
        if (!Directory.Exists(task.ScriptedDirectory))
        {
            return [];
        }

        var scenarios = new List<ScriptedScenario>();
        foreach (var file in Directory.EnumerateFiles(task.ScriptedDirectory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                var scenario = JsonSerializer.Deserialize<ScriptedScenario>(File.ReadAllText(file), Json)
                    ?? throw new JsonException("empty file");
                // The name becomes part of directory names (temp sandbox, kept workspace) and of report keys.
                if (!IsValidName(scenario.Name))
                {
                    throw new BenchmarkUsageException(
                        $"Scripted scenario '{task.Id}/{Path.GetFileName(file)}': name must be lower-case letters, digits and '-' (2 to 49 characters).");
                }
                scenarios.Add(scenario);
            }
            catch (JsonException ex)
            {
                throw new BenchmarkUsageException($"Invalid scripted scenario '{task.Id}/{Path.GetFileName(file)}': {ex.Message}");
            }
        }

        return scenarios
            .OrderBy(s => s.Name == ScriptedScenario.SolveName ? 0 : 1)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static void Validate(BenchmarkTask task)
    {
        var folder = Path.GetFileName(task.Directory);
        if (!ValidId().IsMatch(task.Id ?? string.Empty))
        {
            throw new BenchmarkUsageException($"Task '{folder}': id must be lower-case letters, digits and '-'.");
        }
        if (!string.Equals(task.Id, folder, StringComparison.Ordinal))
        {
            throw new BenchmarkUsageException($"Task '{folder}': id '{task.Id}' must equal the folder name.");
        }
        if (!KnownToolchains.Contains(task.Toolchain))
        {
            throw new BenchmarkUsageException($"Task '{task.Id}': unknown toolchain '{task.Toolchain}' (known: {string.Join(", ", KnownToolchains)}).");
        }
        if (task.Prompt is null || !task.Prompt.TryGetValue(BenchmarkTask.DefaultLanguage, out var prompt) || string.IsNullOrWhiteSpace(prompt))
        {
            throw new BenchmarkUsageException($"Task '{task.Id}': an '{BenchmarkTask.DefaultLanguage}' prompt is required.");
        }
        if (task.FollowUps.Any(f => !f.ContainsKey(BenchmarkTask.DefaultLanguage)))
        {
            throw new BenchmarkUsageException($"Task '{task.Id}': every follow-up needs an '{BenchmarkTask.DefaultLanguage}' prompt.");
        }
        if (task.Verify is null || task.Verify.Args.Count == 0)
        {
            throw new BenchmarkUsageException($"Task '{task.Id}': verify.args is required.");
        }
        if (!Directory.Exists(task.VerifyDirectory) || !Directory.EnumerateFiles(task.VerifyDirectory).Any())
        {
            throw new BenchmarkUsageException($"Task '{task.Id}': the 'verify' folder with the hidden verification is missing.");
        }
        if (task.Limits.WallTimeSeconds <= 0 || task.Limits.MaxTurns <= 0 || task.Limits.MaxModelRoundTrips <= 0 ||
            task.Limits.MaxToolCalls <= 0 || task.Limits.MaxTokens <= 0)
        {
            throw new BenchmarkUsageException($"Task '{task.Id}': every limit must be greater than zero.");
        }
    }
}
