namespace EsCode.Api.Infrastructure;

/// <summary>
/// The browser origins this backend accepts. A packaged desktop app loads its page from <c>file://</c>, which Chromium
/// reports as the origin <c>null</c>, so the backend it starts allows only that; the Vite dev-server origins are for
/// a source checkout. The desktop app sets <see cref="PackagedAppVariable"/> to <c>1</c> when it is packaged.
/// </summary>
public sealed class LocalOriginPolicy
{
    public const string PackagedAppVariable = "ESCODE_PACKAGED_APP";

    private LocalOriginPolicy(bool packagedApp, IReadOnlyList<string> allowedOrigins)
    {
        IsPackagedApp = packagedApp;
        AllowedOrigins = allowedOrigins;
    }

    public bool IsPackagedApp { get; }

    public IReadOnlyList<string> AllowedOrigins { get; }

    public static LocalOriginPolicy Create(bool packagedApp)
        => new(packagedApp, packagedApp ? LocalOrigins.PackagedOrigins : LocalOrigins.AllowedOrigins);

    /// <summary>Packaged mode is on only for the exact value <c>1</c>; anything else keeps the development origins.</summary>
    public static LocalOriginPolicy FromEnvironment()
        => Create(string.Equals(Environment.GetEnvironmentVariable(PackagedAppVariable)?.Trim(), "1", StringComparison.Ordinal));

    public bool IsAllowedOrigin(string? origin)
        => origin is not null && AllowedOrigins.Contains(origin, StringComparer.Ordinal);
}
