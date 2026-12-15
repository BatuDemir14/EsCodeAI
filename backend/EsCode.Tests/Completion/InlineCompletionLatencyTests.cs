using System.Diagnostics;
using EsCode.Application.Models;
using Xunit.Abstractions;

namespace EsCode.Tests.Completion;

/// <summary>
/// Overhead of the backend completion path (settings read, path checks, prompt building, provider resolution,
/// cleaning) with a model that answers instantly. Real model latency is not part of this number.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class InlineCompletionLatencyTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BackendOverhead_WithAnInstantModel_StaysWellUnderTheDebounce()
    {
        var llm = new FakeCompletionLlm();
        using var harness = new CompletionServiceHarness(llm);
        await harness.EnableAsync();
        var prefix = string.Join('\n', Enumerable.Range(0, 400).Select(i => $"const value{i} = compute({i}, \"text\");")) + "\nfunction add(a, b) {\n";
        var suffix = "\n}\n" + string.Join('\n', Enumerable.Range(0, 200).Select(i => $"export const x{i} = {i};"));
        var request = new InlineCompletionRequest("src/big.ts", "typescript", prefix, suffix);

        for (int i = 0; i < 20; i++) await harness.Service.CompleteAsync(request); // warm-up

        const int runs = 200;
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < runs; i++)
        {
            var response = await harness.Service.CompleteAsync(request);
            Assert.Equal(InlineCompletionStatus.Ok, response.Status);
        }
        watch.Stop();

        var averageMs = watch.Elapsed.TotalMilliseconds / runs;
        output.WriteLine($"Inline completion backend overhead: {averageMs:0.000} ms per request (average of {runs}).");
        Assert.True(averageMs < 50, $"Average overhead {averageMs:0.000} ms");
    }
}
