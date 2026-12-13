namespace EsCode.Domain.Models;

public sealed class TerminalCommandResult
{
    public int ExitCode { get; set; }
    public string StdOut { get; set; } = string.Empty;
    public string StdErr { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public bool TimedOut { get; set; }
}
