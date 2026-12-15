namespace EsCode.Application.Interfaces;

/// <summary>Persists workspace hook approvals (root → fingerprint) and the keys of disabled hooks.</summary>
public interface IHookStateStore
{
    string? GetApproval(string rootPath);
    void SetApproval(string rootPath, string fingerprint);
    void RemoveApproval(string rootPath);
    IReadOnlySet<string> GetDisabledKeys();
    void SetDisabled(string hookKey, bool disabled);
}
