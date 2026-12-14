using System.Net;
using System.Text.Json;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// First gate of the local API: the connection must come from this machine, the <c>Host</c> header must name the
/// loopback interface (a page that reaches 127.0.0.1 through DNS rebinding still sends its own host name), and a
/// browser request must come from one of the app's own origins. Anything else gets <c>403</c> before CORS,
/// authentication or a controller sees it.
/// </summary>
public sealed class LocalRequestGuardMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;

    public LocalRequestGuardMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, LocalOriginPolicy origins)
    {
        var rejection = Reject(context, origins);
        if (rejection is null)
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new ApiError(rejection), JsonOptions));
    }

    private static string? Reject(HttpContext context, LocalOriginPolicy policy)
    {
        // Null only happens for in-memory test servers; a real socket always has a remote address.
        var remote = context.Connection.RemoteIpAddress;
        if (remote is not null && !IPAddress.IsLoopback(remote))
        {
            return "Only local connections are accepted.";
        }

        if (!LocalOrigins.IsLoopbackHost(context.Request.Host.Host))
        {
            return "Host header is not a loopback address.";
        }

        var origins = context.Request.Headers.Origin;
        if (origins.Count > 0 && !origins.All(policy.IsAllowedOrigin))
        {
            return "Origin is not allowed.";
        }

        return null;
    }
}
