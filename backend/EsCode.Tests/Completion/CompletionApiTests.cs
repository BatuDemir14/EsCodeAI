using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Services.Completion;
using EsCode.Tests.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EsCode.Tests.Completion;

/// <summary><c>POST /api/completion/inline</c> and <c>GET /api/completion/usage</c> through the real HTTP API with a fake model.</summary>
public sealed class CompletionApiTests : IClassFixture<EsCodeApiFactory>
{
    private readonly FakeCompletionLlm _llm = new();
    private readonly WebApplicationFactory<Program> _factory;

    public CompletionApiTests(EsCodeApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILlmClient>(_llm);
            services.RemoveAll<ILlmClientFactory>();
            services.AddSingleton<ILlmClientFactory>(new FixedLlmClientFactory(_llm));
            services.RemoveAll<InlineCompletionOptions>();
            services.AddSingleton(new InlineCompletionOptions { Timeout = TimeSpan.FromMilliseconds(300) });
            // A fresh backoff per host, so one test's failure does not pause another's completions.
            services.RemoveAll<InlineCompletionBackoff>();
            services.AddSingleton(new InlineCompletionBackoff());
        }));
    }

    private static object Body(string filePath = "src/add.ts", string prefix = "function add(a: number, b: number) {\n", string suffix = "\n}") =>
        new { filePath, language = "typescript", prefix, suffix, openTabSnippets = new[] { new { filePath = "src/types.ts", content = "export type N = number;" } } };

    private async Task SetEnabledAsync(bool enabled)
    {
        var settingsService = _factory.Services.GetRequiredService<ISettingsService>();
        var settings = await settingsService.GetSettingsAsync();
        settings.InlineCompletionEnabled = enabled;
        await settingsService.SaveSettingsAsync(settings);
    }

    [Fact]
    public async Task WithoutToken_Returns401_AndCallsNoModel()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;
        using var response = await client.PostAsJsonAsync("/api/completion/inline", Body());
        using var usage = await client.GetAsync("/api/completion/usage");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, usage.StatusCode);
        Assert.Empty(_llm.Requests);
    }

    [Theory]
    [InlineData("{\"language\":\"ts\",\"prefix\":\"a\",\"suffix\":\"\"}")]
    [InlineData("{\"filePath\":\"\",\"prefix\":\"a\",\"suffix\":\"\"}")]
    [InlineData("{\"filePath\":\"a.ts\",\"suffix\":\"\"}")]
    [InlineData("not json")]
    public async Task MalformedRequests_Return400(string json)
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsync("/api/completion/inline", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_llm.Requests);
    }

    [Fact]
    public async Task TextLargerThan1MB_Returns400()
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/completion/inline", Body(prefix: new string('a', 1_048_577), suffix: ""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("1 MB", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Endpoint_BuildsThePrompt_AndReturnsTheCleanedSuggestion()
    {
        await SetEnabledAsync(true);
        _llm.EnqueueText("Here is the code:\n```ts\n  return a + b;\n}\n```");
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/completion/inline", Body());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("  return a + b;", result.GetProperty("completion").GetString());
        Assert.Equal("ok", result.GetProperty("status").GetString());

        Assert.True(_llm.Requests.TryDequeue(out var call));
        Assert.Equal(256, call!.MaxTokens);
        Assert.Contains("insert", call.Messages[0].Content);
        var user = call.Messages[1].Content;
        Assert.Contains("File: src/add.ts", user);
        Assert.Contains("Language: typescript", user);
        Assert.Contains("function add(a: number, b: number) {\n<CURSOR>\n}", user);
        Assert.Contains("--- src/types.ts ---\nexport type N = number;", user);

        var usage = JsonElement.Parse(await client.GetStringAsync("/api/completion/usage"));
        Assert.True(usage.GetProperty("requests").GetInt32() >= 1);
        Assert.True(usage.GetProperty("promptTokens").GetInt64() >= 120);
    }

    [Fact]
    public async Task WhenDisabled_ReturnsAnEmptySuggestion_WithoutCallingTheModel()
    {
        await SetEnabledAsync(false);
        using var client = _factory.CreateClient();

        var result = JsonElement.Parse(await (await client.PostAsJsonAsync("/api/completion/inline", Body())).Content.ReadAsStringAsync());

        Assert.Equal("", result.GetProperty("completion").GetString());
        Assert.Equal("disabled", result.GetProperty("status").GetString());
        Assert.Empty(_llm.Requests);
    }

    [Fact]
    public async Task SecretFile_ReturnsSkipped_WithoutCallingTheModel()
    {
        await SetEnabledAsync(true);
        using var client = _factory.CreateClient();

        var result = JsonElement.Parse(await (await client.PostAsJsonAsync("/api/completion/inline", Body(filePath: ".env"))).Content.ReadAsStringAsync());

        Assert.Equal("skipped", result.GetProperty("status").GetString());
        Assert.Empty(_llm.Requests);
    }

    [Fact]
    public async Task Timeout_ReturnsAnEmptySuggestion_AndCancelsTheModelCall()
    {
        await SetEnabledAsync(true);
        _llm.EnqueueBlockUntilCancelled();
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/completion/inline", Body());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("", result.GetProperty("completion").GetString());
        Assert.Equal("timeout", result.GetProperty("status").GetString());
        await _llm.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AbortedRequest_CancelsTheModelCall()
    {
        await SetEnabledAsync(true);
        _llm.EnqueueBlockUntilCancelled();
        using var client = _factory.CreateClient();
        using var cts = new CancellationTokenSource();

        var pending = client.PostAsJsonAsync("/api/completion/inline", Body(), cts.Token);
        await _llm.CallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await _llm.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
