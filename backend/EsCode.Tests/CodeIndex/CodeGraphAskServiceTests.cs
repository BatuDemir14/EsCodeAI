using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex.Ask;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;
using EsCode.Tests.Completion;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// "Ask the graph" end to end over a real index and a scripted model: the prompt it sends, the parsed answer,
/// follow-up history, and the Turkish statuses for no index, no model and an offline model.
/// </summary>
public sealed class CodeGraphAskServiceTests : IDisposable
{
    private const string Controller = "api:src/controllers/paymentController.ts";

    private readonly AgentTestHost _host = new();
    private readonly FakeCompletionLlm _llm = new();
    private readonly Workspace _workspace;
    private readonly CodeGraphAskService _service;

    public CodeGraphAskServiceTests()
    {
        _workspace = GraphSampleWorkspace.WriteTo(_host.Workspace);
        _service = new CodeGraphAskService(
            _host.Get<ICodeIndexService>(),
            _host.Get<ISettingsService>(),
            _host.Get<IProviderModelResolver>(),
            new FixedLlmClientFactory(_llm),
            new CodeGraphAskContextBuilder(_host.Get<IWorkspaceService>()))
        { Timeout = TimeSpan.FromSeconds(5) };
    }

    public void Dispose() => _host.Dispose();

    private async Task IndexAsync()
    {
        var index = _host.Get<ICodeIndexService>();
        foreach (var root in _workspace.Roots) await index.BuildAsync(root.Path, force: false);
    }

    private Task<CodeGraphAskResponse> AskAsync(string question = "Bu servis nereye bağlı, ne yapıyor?", IReadOnlyList<CodeGraphAskTurn>? history = null) =>
        _service.AskAsync(_workspace.Roots, new CodeGraphAskRequest(question, NodeId: Controller, Depth: 1, ProviderId: "local-lmstudio", ModelId: "mock-model", History: history));

    [Fact]
    public async Task Ask_SendsGroundedContextWithoutTools_AndReturnsTheParsedAnswer()
    {
        await IndexAsync();
        _llm.EnqueueText("""{"summary":"Ödeme isteğini alır.","whatItDoes":["post() ödemeyi başlatır"],"connections":[{"relation":"callee","node":"PaymentService"}],"flow":["N1","PaymentService"],"nodes":["N1"]}""");

        var response = await AskAsync();

        Assert.Equal(CodeGraphAskStatus.Ok, response.Status);
        Assert.Equal("mock-model", response.ModelId);
        Assert.Equal("local-lmstudio", response.ProviderId);
        var answer = response.Answer!;
        Assert.True(answer.Structured);
        Assert.Equal("Ödeme isteğini alır.", answer.Summary);
        Assert.Equal([Controller, "api:src/services/paymentService.ts"], answer.Flow);
        Assert.Contains(Controller, answer.NodeIds);
        Assert.NotNull(response.Graph);
        Assert.True(response.Context!.Snippets >= 1);

        var call = Assert.Single(_llm.Requests);
        Assert.Null(call.Tools); // read-only: the model gets no tools to act with
        Assert.Contains("Turkish", call.Messages[0].Content);
        var user = call.Messages[^1].Content;
        Assert.Contains("Odak (seçili dosya): N1 = " + Controller, user);
        Assert.Contains("Soru: Bu servis nereye bağlı, ne yapıyor?", user);
        Assert.Contains("class PaymentController", user);
    }

    [Fact]
    public async Task Ask_WithPlainTextFromASmallModel_StillAnswers()
    {
        await IndexAsync();
        _llm.EnqueueText("PaymentController, PaymentService sınıfını çağırır (src/services/paymentService.ts:4).");

        var response = await AskAsync();

        Assert.Equal(CodeGraphAskStatus.Ok, response.Status);
        Assert.False(response.Answer!.Structured);
        Assert.Contains("api:src/services/paymentService.ts", response.Answer.NodeIds);
    }

    [Fact]
    public async Task Ask_FollowUp_SendsTheEarlierTurns()
    {
        await IndexAsync();
        _llm.EnqueueText("""{"summary":"ok"}""");

        await AskAsync("Peki kim kullanıyor?", [new CodeGraphAskTurn("Ne yapıyor?", "Ödeme alır.")]);

        var call = Assert.Single(_llm.Requests);
        Assert.Equal(["system", "user", "assistant", "user"], call.Messages.Select(m => m.Role));
        Assert.Equal("Ödeme alır.", call.Messages[2].Content);
    }

    [Fact]
    public async Task Ask_WithoutIndex_SaysToIndex_AndCallsNoModel()
    {
        var response = await AskAsync();

        Assert.Equal(CodeGraphAskStatus.NotIndexed, response.Status);
        Assert.Contains("İndeksle", response.Message);
        Assert.Empty(_llm.Requests);
    }

    [Fact]
    public async Task Ask_WithoutFocus_SaysWhatToDo()
    {
        var response = await _service.AskAsync(_workspace.Roots, new CodeGraphAskRequest("Ne yapıyor?"));

        Assert.Equal(CodeGraphAskStatus.NoFocus, response.Status);
        Assert.Empty(_llm.Requests);
    }

    [Fact]
    public async Task Ask_WithNoEnabledProvider_SaysToOpenModelStudio()
    {
        await IndexAsync();
        var settings = _host.Get<ISettingsService>();
        foreach (var provider in await settings.GetProvidersAsync())
        {
            provider.IsEnabled = false;
            await settings.SaveProviderAsync(provider, null);
        }

        var response = await AskAsync();

        Assert.Equal(CodeGraphAskStatus.NoModel, response.Status);
        Assert.Contains("Model Studio", response.Message);
        Assert.Empty(_llm.Requests);
    }

    [Fact]
    public async Task Ask_WhenTheModelIsOffline_SaysSoInTurkish()
    {
        await IndexAsync();
        _llm.EnqueueFailure(new LlmApiException(LlmErrorKind.Network, null, "connection refused"));

        var response = await AskAsync();

        Assert.Equal(CodeGraphAskStatus.ModelOffline, response.Status);
        Assert.Contains("Model Studio", response.Message);
        Assert.DoesNotContain("connection refused", response.Message);
        Assert.Null(response.Answer);
    }

    [Fact]
    public async Task Ask_WhenTheModelNeverAnswers_TimesOutAsOffline()
    {
        await IndexAsync();
        _llm.EnqueueBlockUntilCancelled();
        var service = new CodeGraphAskService(
            _host.Get<ICodeIndexService>(),
            _host.Get<ISettingsService>(),
            _host.Get<IProviderModelResolver>(),
            new FixedLlmClientFactory(_llm),
            new CodeGraphAskContextBuilder(_host.Get<IWorkspaceService>()))
        { Timeout = TimeSpan.FromMilliseconds(200) };

        var response = await service.AskAsync(_workspace.Roots, new CodeGraphAskRequest("Ne yapıyor?", NodeId: Controller));

        Assert.Equal(CodeGraphAskStatus.ModelOffline, response.Status);
        Assert.Contains("yanıt vermedi", response.Message);
    }

    [Fact]
    public async Task Ask_WithAModelError_DoesNotLeakTheProviderText()
    {
        await IndexAsync();
        _llm.EnqueueFailure(new LlmApiException(LlmErrorKind.Auth, 401, "invalid key sk-secret-echo"));

        var response = await AskAsync();

        Assert.Equal(CodeGraphAskStatus.ModelError, response.Status);
        Assert.DoesNotContain("sk-secret-echo", response.Message);
    }
}
