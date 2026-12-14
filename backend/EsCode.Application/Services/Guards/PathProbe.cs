namespace EsCode.Application.Services.Guards;

/// <summary>
/// How a guard asks the file system about a path a command names (relative paths are resolved by the caller,
/// against the command's working directory). <see cref="Unknown"/> answers "exists, not a folder" for everything,
/// so a guard without file-system access errs on the side of asking.
/// </summary>
public sealed record PathProbe(Func<string, bool> Exists, Func<string, bool> IsDirectory)
{
    public static PathProbe Unknown { get; } = new(_ => true, _ => false);
}
