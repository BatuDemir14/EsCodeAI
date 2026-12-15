using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// The optional model evaluator of Auto mode (issue #55): a configured (cheap) model reads the user's request and the
/// proposed action (<see cref="PermissionEvaluatorPrompt"/>) and answers in the strict schema of
/// <see cref="PermissionVerdictParser"/>. It fails closed: no evaluator model in the settings, a provider error, a
/// timeout (<see cref="AppSettings.PermissionEvaluatorTimeoutSeconds"/>, default 10 s) or an answer outside the schema
/// is <see cref="PermissionVerdict.Unavailable"/>, so the action is asked about.
/// </summary>
public sealed class ModelPermissionEvaluator : IPermissionEvaluator
{
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 30;
    private const int MaxAnswerTokens = 200;

    private readonly IProviderModelResolver _resolver;
    private readonly ILlmClientFactory _clients;

    public ModelPermissionEvaluator(IProviderModelResolver resolver, ILlmClientFactory clients)
    {
        _resolver = resolver;
        _clients = clients;
    }

    public async Task<PermissionEvaluation> EvaluateAsync(PermissionCheck check, AppSettings settings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.PermissionEvaluatorModelId))
        {
            return PermissionEvaluation.Unavailable("Değerlendirici modeli ayarlı değil; güvenli tarafta kalınıp soruldu.");
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(settings.PermissionEvaluatorTimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var answer = await AskAsync(check, settings, timeout, cts.Token).WaitAsync(timeout, ct);
            return PermissionVerdictParser.TryParse(answer)
                ?? PermissionEvaluation.Unavailable("Değerlendiricinin yanıtı beklenen biçimde değildi; soruldu.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            return PermissionEvaluation.Unavailable($"Değerlendirici {timeout.TotalSeconds:0} saniye içinde yanıt vermedi; soruldu.");
        }
        catch (Exception ex)
        {
            return PermissionEvaluation.Unavailable($"Değerlendirici hata verdi ({ex.GetType().Name}); soruldu.");
        }
    }

    private async Task<string> AskAsync(PermissionCheck check, AppSettings settings, TimeSpan timeout, CancellationToken ct)
    {
        var (provider, apiKey, modelId) = await _resolver.ResolveAsync(
            settings.PermissionEvaluatorProviderId, settings.PermissionEvaluatorModelId, settings, ct);
        var request = new LlmCompletionRequest(
            provider,
            apiKey,
            modelId,
            [new LlmChatMessage("system", PermissionEvaluatorPrompt.SystemPrompt), new LlmChatMessage("user", PermissionEvaluatorPrompt.BuildUserPrompt(check))],
            Tools: null,
            Temperature: 0,
            MaxTokens: MaxAnswerTokens,
            FirstByteTimeout: timeout);

        var text = new StringBuilder();
        await foreach (var chunk in _clients.CreateClient(provider.Kind).StreamChatAsync(request, ct).WithCancellation(ct))
        {
            if (!string.IsNullOrEmpty(chunk.ContentDelta)) text.Append(chunk.ContentDelta);
            // A runaway answer is not a verdict: stop reading, the parser refuses it.
            if (text.Length > PermissionVerdictParser.MaxAnswerChars) break;
        }
        return text.ToString();
    }
}
