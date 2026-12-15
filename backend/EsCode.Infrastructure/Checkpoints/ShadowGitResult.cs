using System.Text;

namespace EsCode.Infrastructure.Checkpoints;

public sealed record ShadowGitResult(int ExitCode, byte[] StdOut, string StdErr, string Command)
{
    public string Text => Encoding.UTF8.GetString(StdOut).Trim();

    /// <summary>Standard output split at NUL bytes (the <c>-z</c> format), without empty entries.</summary>
    public List<string> Entries =>
        Encoding.UTF8.GetString(StdOut).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();

    public ShadowGitResult EnsureSuccess()
    {
        if (ExitCode != 0)
        {
            var detail = StdErr.Trim();
            throw new ShadowGitException($"git {Command} failed ({ExitCode}): {(detail.Length > 400 ? detail[..400] : detail)}");
        }
        return this;
    }
}
