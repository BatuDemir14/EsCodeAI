namespace EsCode.Infrastructure.Checkpoints;

/// <summary>A shadow-repository Git command could not be started, timed out or failed.</summary>
public sealed class ShadowGitException : Exception
{
    public ShadowGitException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
