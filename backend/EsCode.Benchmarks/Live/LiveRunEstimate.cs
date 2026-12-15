using System.Globalization;
using EsCode.Application.Services.Pricing;
using EsCode.Benchmarks.Definitions;
using EsCode.Benchmarks.Running;

namespace EsCode.Benchmarks.Live;

/// <summary>The upper bound of what a live run can consume, from the per-task caps. Shown before the run starts.</summary>
public sealed record LiveRunEstimate(int TaskCount, long TokenCeiling, decimal? CostCeilingUsd, int WallTimeCeilingSeconds)
{
    public static LiveRunEstimate For(IReadOnlyList<BenchmarkTask> tasks, ModelTarget target)
    {
        long tokens = tasks.Sum(t => (long)t.Limits.MaxTokens);
        var pricing = UsageCostCalculator.ResolvePricing(target.Provider, target.ModelId);

        // Rough on purpose: every capped token billed at the dearer of the input and output price.
        decimal? cost = pricing is null
            ? null
            : decimal.Round(tokens * Math.Max(pricing.InputPerMTok, pricing.OutputPerMTok) / 1_000_000m, 2);

        return new LiveRunEstimate(tasks.Count, tokens, cost, tasks.Sum(t => t.Limits.WallTimeSeconds));
    }

    public IReadOnlyList<string> Describe(ModelTarget target)
    {
        var inv = CultureInfo.InvariantCulture;
        return
        [
            string.Create(inv, $"Live run: {TaskCount} task(s) with model {target.ModelId} ({target.ProviderLabel})."),
            string.Create(inv, $"Token ceiling from the task caps: {TokenCeiling:N0} tokens (prompt + completion)."),
            CostCeilingUsd.HasValue
                ? string.Create(inv, $"Rough cost ceiling: {CostCeilingUsd.Value:0.00} USD (every capped token at the dearer of the input/output price).")
                : "Rough cost ceiling: unknown (no price configured for this model; set the price to get an estimate).",
            string.Create(inv, $"Wall-time ceiling: {WallTimeCeilingSeconds / 60.0:0.#} minutes."),
            "WARNING: code written by the model is executed on this machine UNSANDBOXED, with your user rights: it can",
            "use the network and read or write any file you can. Only the environment is scrubbed (no keys or tokens)",
            "and the working directory is a temp folder. Use a container, a VM or a throwaway account if that is not acceptable."
        ];
    }
}
