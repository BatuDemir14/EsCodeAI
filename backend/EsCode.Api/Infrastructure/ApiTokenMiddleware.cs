using System.Net.Http.Headers;
using System.Text.Json;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Rejects every request that does not carry the session token with <c>401</c>, except endpoints marked
/// <see cref="AllowWithoutApiTokenAttribute"/>. Runs after CORS so the desktop client can read the 401.
/// </summary>
public sealed class ApiTokenMiddleware
{
    /// <summary><c>HttpContext.Items</c> key holding whether the request presented the valid token.</summary>
    public const string AuthorizedItemKey = "EsCode.ApiTokenAuthorized";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ApiSessionToken _token;

    public ApiTokenMiddleware(RequestDelegate next, ApiSessionToken token)
    {
        _next = next;
        _token = token;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var authorized = _token.Matches(ReadBearerToken(context.Request));
        context.Items[AuthorizedItemKey] = authorized;

        var isOpenEndpoint = context.GetEndpoint()?.Metadata.GetMetadata<AllowWithoutApiTokenAttribute>() is not null;
        if (authorized || isOpenEndpoint)
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer";
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(
            JsonSerializer.Serialize(new ApiError("Missing or invalid API session token."), JsonOptions));
    }

    private static string? ReadBearerToken(HttpRequest request)
    {
        var values = request.Headers.Authorization;
        if (values.Count != 1 || !AuthenticationHeaderValue.TryParse(values[0], out var header))
        {
            return null;
        }

        return string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ? header.Parameter : null;
    }
}
