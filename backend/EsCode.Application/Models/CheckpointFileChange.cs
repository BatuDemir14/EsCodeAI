namespace EsCode.Application.Models;

/// <summary>One file a restore changes. <paramref name="Path"/> is relative to its root and uses forward slashes.</summary>
/// <param name="Change">
/// <see cref="Modify"/> (content goes back), <see cref="Delete"/> (created after the checkpoint) or
/// <see cref="Recreate"/> (deleted after the checkpoint).
/// </param>
public sealed record CheckpointFileChange(string Path, string Change)
{
    public const string Modify = "modify";
    public const string Delete = "delete";
    public const string Recreate = "recreate";
}
