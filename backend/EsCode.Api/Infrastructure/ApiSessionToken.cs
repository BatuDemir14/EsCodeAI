using System.Security.Cryptography;
using System.Text;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// The per-launch secret every <c>/api</c> request has to present as <c>Authorization: Bearer &lt;token&gt;</c>.
/// Whoever starts the backend (the Electron main process or a launcher script) generates it and hands it over in
/// the <see cref="EnvironmentVariable"/> environment variable; it is never accepted from a URL, a config file or
/// the command line, and it is never logged. Only a hash is kept in memory.
/// </summary>
public sealed class ApiSessionToken
{
    public const string EnvironmentVariable = "ESCODE_API_TOKEN";
    public const int MinimumLength = 32;

    private readonly byte[] _hash;

    public ApiSessionToken(string token, bool wasSupplied = true)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Trim().Length < MinimumLength)
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariable} must be at least {MinimumLength} characters of random data " +
                "(for example 32 random bytes, hex encoded).");
        }

        _hash = Hash(token.Trim());
        WasSupplied = wasSupplied;
    }

    /// <summary>False when no launcher supplied a token and a throwaway one was generated (nobody can call the API).</summary>
    public bool WasSupplied { get; }

    /// <summary>
    /// Reads the token from the environment and removes the variable from this process, so that commands the
    /// terminal or the agent start later do not inherit it. Without a supplied token a random one is generated:
    /// the API then fails closed instead of running unauthenticated.
    /// </summary>
    public static ApiSessionToken FromEnvironment()
    {
        var supplied = Environment.GetEnvironmentVariable(EnvironmentVariable);
        Environment.SetEnvironmentVariable(EnvironmentVariable, null);

        return string.IsNullOrWhiteSpace(supplied)
            ? new ApiSessionToken(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), wasSupplied: false)
            : new ApiSessionToken(supplied);
    }

    /// <summary>Constant-time comparison; hashing first keeps the timing independent of the candidate's length.</summary>
    public bool Matches(string? candidate)
        => candidate is not null && CryptographicOperations.FixedTimeEquals(Hash(candidate), _hash);

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
