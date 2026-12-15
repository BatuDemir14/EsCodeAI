namespace EsCode.Infrastructure.Web.Search;

/// <summary>A search request failed; the message is safe to show to the model and the user (no key, no body).</summary>
public sealed class WebSearchException : Exception
{
    public WebSearchException(string message)
        : base(message)
    {
    }
}
