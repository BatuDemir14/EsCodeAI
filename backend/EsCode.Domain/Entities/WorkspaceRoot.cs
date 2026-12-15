namespace EsCode.Domain.Entities;

/// <summary>One project folder of a <see cref="Workspace"/>. Files inside it are addressed as <c>Name:relative/path</c>.</summary>
public sealed class WorkspaceRoot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
}
