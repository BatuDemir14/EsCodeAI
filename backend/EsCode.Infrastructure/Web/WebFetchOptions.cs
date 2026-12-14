namespace EsCode.Infrastructure.Web;

/// <summary>Limits of one <c>web_fetch</c> call.</summary>
public sealed record WebFetchOptions
{
    /// <summary>Largest (decompressed) response body that is read; a larger one is refused.</summary>
    public int MaxResponseBytes { get; init; } = 2 * 1024 * 1024;

    /// <summary>Time for the whole fetch, redirects and body included.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Redirects followed before the fetch is refused.</summary>
    public int MaxRedirects { get; init; } = 5;

    /// <summary>Characters of readable text handed to the model.</summary>
    public int MaxTextChars { get; init; } = HtmlTextExtractor.DefaultMaxChars;
}
