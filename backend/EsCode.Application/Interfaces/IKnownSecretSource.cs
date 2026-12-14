namespace EsCode.Application.Interfaces;

/// <summary>
/// Supplies secret values the app holds (provider API keys, web search keys, MCP environment and header values,
/// secret hook environment values, the per-launch API token) so exports can remove them wherever they appear.
/// </summary>
public interface IKnownSecretSource
{
    /// <summary>Plain secret values to remove; may be empty.</summary>
    Task<IReadOnlyCollection<string>> GetSecretValuesAsync(IReadOnlyList<string> workspaceRoots, CancellationToken ct = default);

    /// <summary>True when <paramref name="candidate"/> is a secret this source can only recognise, not list (e.g. a hashed token).</summary>
    bool IsSecret(string candidate) => false;
}
