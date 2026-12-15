using EsCode.Application.Models;

namespace EsCode.Application.Services.Agent;

/// <summary>Turns a failed model call into what the user sees: a short Turkish message, with the raw detail kept separate.</summary>
public static class LlmErrorPresenter
{
    public static AgentErrorInfo FromException(Exception exception, string? providerId = null, string? modelId = null)
    {
        if (exception is LlmApiException api)
        {
            var message = api.Kind == LlmErrorKind.ModelUnavailable && !string.IsNullOrWhiteSpace(modelId)
                ? ModelUnavailableMessage(modelId)
                : UserMessage(api.Kind, api.Attempts);
            return new AgentErrorInfo(api.Kind.ToString(), message, api.Message, providerId, modelId);
        }

        return new AgentErrorInfo(
            LlmErrorKind.Unknown.ToString(),
            UserMessage(LlmErrorKind.Unknown, attempts: 1),
            exception.Message);
    }

    public static string UserMessage(LlmErrorKind kind, int attempts)
    {
        var text = kind switch
        {
            LlmErrorKind.RateLimit => "Model sağlayıcısının istek limiti doldu.",
            LlmErrorKind.Overloaded => "Model sağlayıcısı şu anda aşırı yoğun.",
            LlmErrorKind.Network => "Model sağlayıcısına ulaşılamadı. Bağlantınızı ve sağlayıcı adresini kontrol edin.",
            LlmErrorKind.Auth => "API anahtarı geçersiz veya bu model için yetkiniz yok. Ayarlardan sağlayıcı anahtarını kontrol edin.",
            LlmErrorKind.ContextTooLarge => "İstek modelin bağlam sınırını aşıyor. Sohbeti kısaltın veya yeni bir sohbet başlatın.",
            LlmErrorKind.BadRequest => "Model sağlayıcısı isteği reddetti.",
            LlmErrorKind.NoResponse =>
                "Model belirlenen sürede yanıt vermeye başlamadı. Model yoğun olabilir ya da bu anahtarın (ör. ücretsiz katman) bu modele erişimi olmayabilir. Başka bir model deneyin veya Ayarlar > Ajanlar'dan \"Model Yanıtı Bekleme Süresi\"ni artırın.",
            LlmErrorKind.ModelUnavailable => "Model artık kullanılamıyor. Model Studio'da listeyi yenileyip başka bir model seçin.",
            _ => "Model yanıtı alınırken beklenmeyen bir hata oluştu."
        };

        return attempts > 1 ? $"{text} {attempts} kez denendi." : text;
    }

    public static string ModelUnavailableMessage(string modelId) =>
        $"Model artık kullanılamıyor: {modelId}. Model Studio'da listeyi yenileyip başka bir model seçin.";
}
