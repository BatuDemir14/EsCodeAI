using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// "Ask the graph": queries the sub-graph around the selected file or the search on screen, builds a grounded
/// and capped context (<see cref="CodeGraphAskContextBuilder"/>), sends it with the question to the chosen model
/// once (no tools: it cannot write files or run commands) and parses the answer leniently
/// (<see cref="CodeGraphAnswerParser"/>). Expected failures — no index, no match, no model, model offline —
/// come back as a status with a Turkish message, never as an exception. Only kinds and statuses are logged,
/// never the question, the code or the provider's text.
/// </summary>
public sealed class CodeGraphAskService : ICodeGraphAskService
{
    private const double Temperature = 0.1;

    private readonly ICodeIndexService _index;
    private readonly ISettingsService _settings;
    private readonly IProviderModelResolver _resolver;
    private readonly ILlmClientFactory _clients;
    private readonly CodeGraphAskContextBuilder _contextBuilder;
    private readonly ILogger<CodeGraphAskService> _logger;

    public CodeGraphAskService(
        ICodeIndexService index,
        ISettingsService settings,
        IProviderModelResolver resolver,
        ILlmClientFactory clients,
        CodeGraphAskContextBuilder contextBuilder,
        ILogger<CodeGraphAskService>? logger = null)
    {
        _index = index;
        _settings = settings;
        _resolver = resolver;
        _clients = clients;
        _contextBuilder = contextBuilder;
        _logger = logger ?? NullLogger<CodeGraphAskService>.Instance;
    }

    /// <summary>Longest wait for the model's whole answer; local models on a laptop can be slow.</summary>
    public TimeSpan Timeout { get; init; } = CodeGraphAskLimits.DefaultTimeout;

    public async Task<CodeGraphAskResponse> AskAsync(
        IReadOnlyList<WorkspaceRoot> roots,
        CodeGraphAskRequest request,
        Func<CodeGraphAskEvent, Task>? onEvent = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.NodeId) && string.IsNullOrWhiteSpace(request.Query))
        {
            return CodeGraphAskResponse.Failure(CodeGraphAskStatus.NoFocus,
                "Önce grafikte bir arama yapın ya da bir dosya seçin; soru o grafiğe göre yanıtlanır.");
        }

        var graph = _index.QueryGraph(roots, new CodeGraphQuery(
            string.IsNullOrWhiteSpace(request.NodeId) ? request.Query : null,
            string.IsNullOrWhiteSpace(request.NodeId) ? null : request.NodeId,
            request.Depth,
            CodeGraphAskLimits.GraphMaxNodes,
            string.IsNullOrWhiteSpace(request.Direction) ? CodeGraphQuery.DirectionBoth : request.Direction));

        if (!graph.Indexed)
        {
            return CodeGraphAskResponse.Failure(CodeGraphAskStatus.NotIndexed,
                "Bu çalışma alanı henüz indekslenmedi. Soruyu yanıtlamak için önce \"İndeksle\" ile kod indeksini oluşturun.", graph);
        }
        if (graph.NodeCount == 0)
        {
            return CodeGraphAskResponse.Failure(CodeGraphAskStatus.NoMatch,
                "Seçili dosya ya da arama indekste bulunamadı. Kodda geçen bir adla yeniden arayın.", graph);
        }

        var settings = await _settings.GetSettingsAsync(ct);
        var context = await _contextBuilder.BuildAsync(graph, roots, settings.IgnoredDirectories, ct);
        var info = new CodeGraphAskContextInfo(context.NodeIds.Count, context.EdgeCount, context.Snippets.Count, context.SkippedSecretFiles.Count, context.Truncated);

        LlmProviderConfig provider;
        string apiKey, modelId;
        try
        {
            (provider, apiKey, modelId) = await _resolver.ResolveAsync(request.ProviderId, request.ModelId, settings, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            return CodeGraphAskResponse.Failure(CodeGraphAskStatus.NoModel,
                "Etkin bir model yok. Model Studio'dan bir sağlayıcı ekleyin ya da etkinleştirin ve bir model seçin.", graph);
        }
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return CodeGraphAskResponse.Failure(CodeGraphAskStatus.NoModel,
                $"\"{provider.Name}\" için bir model seçilmemiş. Model Studio'dan bir model seçin.", graph);
        }

        var messages = CodeGraphAskPrompt.Build(request.Question, context, request.NodeId, request.History);
        var continuing = !string.IsNullOrEmpty(request.ContinueFrom);
        if (continuing)
        {
            messages.Add(new LlmChatMessage("assistant", request.ContinueFrom!));
            messages.Add(new LlmChatMessage("user", CodeGraphAskPrompt.ContinueInstruction));
        }

        if (onEvent is not null)
        {
            await onEvent(new CodeGraphAskEvent(CodeGraphAskEvent.Context, Handles: context.Handles, ProviderName: provider.Name, ModelId: modelId));
        }

        string text;
        bool cutOff;
        try
        {
            var maxOutput = TokenBudgetCalculator.Resolve(provider, modelId, settings).MaxOutputTokens;
            var call = new LlmCompletionRequest(
                provider,
                apiKey,
                modelId,
                messages,
                Tools: null,
                Temperature,
                Math.Clamp(maxOutput, 512, CodeGraphAskLimits.MaxOutputTokens),
                // OpenAI-compatible endpoints (Gemini 3.x above all) think by default and the thinking counts against
                // the output cap: ask for little. Rejected by a model, the client retries without it.
                provider.Kind == LlmProviderKind.OpenAiCompatible ? ThinkingLevel.Low : ThinkingLevel.Off,
                // A continuation goes on with the text it was given; JSON mode would start a new object.
                JsonResponse: !continuing);
            (text, cutOff) = await CallAsync(call, provider.Kind, onEvent, ct);
            if (continuing) text = request.ContinueFrom + text;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Graph question timed out after {Timeout} s.", Timeout.TotalSeconds);
            return Offline(provider, modelId, graph, $"Model {Timeout.TotalSeconds:0} saniyede yanıt vermedi.");
        }
        catch (LlmApiException ex)
        {
            _logger.LogWarning("Graph question failed ({Kind}, HTTP {Status}).", ex.Kind, ex.StatusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none");
            return Failed(ex, provider, modelId, graph);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning("Graph question failed ({Type}).", ex.GetType().Name);
            return Offline(provider, modelId, graph, "Modele bağlanılamadı.");
        }

        var answer = CodeGraphAnswerParser.Parse(text, graph, context, cutOff);
        return new CodeGraphAskResponse(CodeGraphAskStatus.Ok, null, answer, graph, info, provider.Id, provider.Name, modelId);
    }

    /// <summary>The answer text and whether it stopped at the output limit (or at the length the service reads).</summary>
    private async Task<(string Text, bool CutOff)> CallAsync(
        LlmCompletionRequest call,
        LlmProviderKind kind,
        Func<CodeGraphAskEvent, Task>? onEvent,
        CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        var client = _clients.CreateClient(kind);
        var answer = new StringBuilder();
        bool cutOff = false;
        await foreach (var chunk in client.StreamChatAsync(call, timeout.Token))
        {
            if (!string.IsNullOrEmpty(chunk.ContentDelta))
            {
                answer.Append(chunk.ContentDelta);
                if (onEvent is not null) await onEvent(new CodeGraphAskEvent(CodeGraphAskEvent.Delta, Text: chunk.ContentDelta));
            }
            if (string.Equals(chunk.FinishReason, LlmFinishReasons.Length, StringComparison.OrdinalIgnoreCase)) cutOff = true;
            if (answer.Length >= CodeGraphAskLimits.MaxAnswerChars)
            {
                cutOff = true;
                break;
            }
        }
        return (answer.ToString(), cutOff);
    }

    private static CodeGraphAskResponse Failed(LlmApiException ex, LlmProviderConfig provider, string modelId, CodeGraphResult graph)
    {
        var name = $"{provider.Name} / {modelId}";
        return ex.Kind switch
        {
            LlmErrorKind.Network or LlmErrorKind.NoResponse => Offline(provider, modelId, graph,
                provider.IsLocal ? $"{name} çalışmıyor ya da yanıt vermiyor. LM Studio / Ollama sunucusunun açık olduğundan emin olun." : $"{name} yanıt vermiyor."),
            LlmErrorKind.ModelUnavailable => Offline(provider, modelId, graph, $"\"{modelId}\" modeli sağlayıcıda yok ya da yüklü değil."),
            LlmErrorKind.Auth => Error(provider, modelId, graph, $"{provider.Name} API anahtarını kabul etmedi. Model Studio'dan anahtarı kontrol edin."),
            LlmErrorKind.ContextTooLarge => Error(provider, modelId, graph, "Bağlam modele sığmadı. Derinliği azaltıp tek bir dosya seçerek yeniden sorun."),
            LlmErrorKind.RateLimit or LlmErrorKind.Overloaded => Error(provider, modelId, graph, $"{name} şu an yoğun ya da kota doldu. Biraz sonra yeniden deneyin."),
            _ => Error(provider, modelId, graph, $"{name} isteği reddetti (HTTP {ex.StatusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}).")
        };
    }

    private static CodeGraphAskResponse Offline(LlmProviderConfig provider, string modelId, CodeGraphResult graph, string reason) =>
        new(CodeGraphAskStatus.ModelOffline, reason + " Model Studio'dan bağlantıyı test edin ya da başka bir model seçin.", null, graph, null, provider.Id, provider.Name, modelId);

    private static CodeGraphAskResponse Error(LlmProviderConfig provider, string modelId, CodeGraphResult graph, string message) =>
        new(CodeGraphAskStatus.ModelError, message, null, graph, null, provider.Id, provider.Name, modelId);
}
