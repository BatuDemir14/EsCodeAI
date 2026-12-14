namespace EsCode.Infrastructure.Worktrees;

/// <summary>Outcome of one Git call in the user's repository.</summary>
public sealed record WorktreeGitResult(int ExitCode, byte[] StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;

    public string Text => System.Text.Encoding.UTF8.GetString(StandardOutput);

    public string Trimmed => Text.Trim();

    /// <summary>Entries of a <c>-z</c> output.</summary>
    public string[] NulSeparated => Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
}
