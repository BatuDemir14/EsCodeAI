namespace EsCode.Application.Services.Guards;

/// <summary>
/// Which shell will read a command line; it decides what <c>#</c>, backslash, single quotes, backticks and <c>^</c>
/// mean. <see cref="Unknown"/> is the conservative default: <c>#</c> never starts a comment (so text after it is
/// still checked) and both readings of a backslash are considered for paths.
/// </summary>
public enum ShellDialect
{
    Unknown = 0,
    Posix = 1,
    PowerShell = 2,
    Cmd = 3
}
