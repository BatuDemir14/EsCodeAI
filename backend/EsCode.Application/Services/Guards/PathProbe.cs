namespace EsCode.Application.Services.Guards;

/// <summary>
/// How a guard asks the file system about a path a command names (relative paths are resolved by the caller,
/// against the command's working directory). <see cref="Unknown"/> answers "exists, not a folder" for everything
/// and reads nothing, so a guard without file-system access errs on the side of asking.
/// </summary>
/// <param name="ReadText">Reads a small text file (e.g. <c>package.json</c>, to see what <c>npm run x</c> runs); null when unavailable.</param>
/// <param name="IsInsideWorkspace">True when the path's REAL location (symlinks resolved) is inside the workspace root; null when unknown (never inside).</param>
public sealed record PathProbe(
    Func<string, bool> Exists,
    Func<string, bool> IsDirectory,
    Func<string, string?>? ReadText = null,
    Func<string, bool>? IsInsideWorkspace = null)
{
    public static PathProbe Unknown { get; } = new(_ => true, _ => false);
}
