namespace EsCode.Application.Services.Guards;

/// <summary>
/// What the scope guard compares between two versions of a project manifest: identity/version fields (label →
/// value as written) and the removable entries (dependencies, scripts) by name.
/// </summary>
public sealed record ManifestSnapshot(IReadOnlyDictionary<string, string> Identity, IReadOnlySet<string> Entries);
