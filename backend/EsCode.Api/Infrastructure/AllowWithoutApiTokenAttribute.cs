namespace EsCode.Api.Infrastructure;

/// <summary>
/// Marks the few endpoints that answer without the session token. Everything else under the API is
/// authenticated by <see cref="ApiTokenMiddleware"/> by default, so a new endpoint cannot be left open by accident.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowWithoutApiTokenAttribute : Attribute
{
}
