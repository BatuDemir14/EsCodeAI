using EsCode.Application.Interfaces;

namespace EsCode.Api.Infrastructure;

/// <summary>
/// Lets exports recognise the per-launch API token. Only its hash is in memory, so it cannot be listed; a candidate
/// string is compared against it instead (<see cref="ApiSessionToken.Matches"/>).
/// </summary>
public sealed class ApiTokenSecretSource : IKnownSecretSource
{
    private readonly ApiSessionToken _token;

    public ApiTokenSecretSource(ApiSessionToken token) => _token = token;

    public Task<IReadOnlyCollection<string>> GetSecretValuesAsync(IReadOnlyList<string> workspaceRoots, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyCollection<string>>([]);

    public bool IsSecret(string candidate) => candidate.Length >= ApiSessionToken.MinimumLength && _token.Matches(candidate);
}
