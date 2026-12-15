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

    /// <summary>
    /// Proof that this backend holds the token, without the client sending it: hex HMAC-SHA256 keyed with
    /// SHA-256(token) over <c>"{challenge}:{localPort}"</c>. A launcher sends a fresh random challenge to
    /// <c>/api/health</c> and checks the proof before it sends the token anywhere, so a foreign process that took the
    /// port never sees the token. The port is part of the input, so a relay to a real backend on another port fails.
    /// Returns null for a challenge that is not 32–128 hex characters.
    /// </summary>
    public string? ProofFor(string? challenge, int localPort)
    {
        if (!IsValidChallenge(challenge)) return null;
        var input = Encoding.UTF8.GetBytes($"{challenge}:{localPort.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(_hash, input));
    }

    public static bool IsValidChallenge(string? challenge)
        => challenge is { Length: >= 32 and <= 128 } && challenge.All(char.IsAsciiHexDigit);

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
