namespace EsCode.Infrastructure.Web;

/// <summary>Result of one fetch: either readable text or the reason it was refused or failed.</summary>
public sealed record WebFetchOutcome(
    bool Success,
    string Error,
    Uri? FinalUri = null,
    int StatusCode = 0,
    string ContentType = "",
    string Text = "",
    int Redirects = 0)
{
    public static WebFetchOutcome Fail(string error, Uri? at = null, int status = 0, int redirects = 0) =>
        new(false, error, at, status, Redirects: redirects);
}
