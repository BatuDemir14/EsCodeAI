namespace EsCode.Application.Services.Guards;

/// <summary>How a command the classifier reported is handled (issue #52).</summary>
public enum CommandGuardLevel
{
    /// <summary>An ordinary database data change: the normal terminal approval policy applies; the approval shows the SQL.</summary>
    Inform = 0,

    /// <summary>Always asked (one-time approval only), whatever the terminal policy; refused in read-only modes.</summary>
    Ask = 1,

    /// <summary>Never run (destructive database statements), unless the user enabled <c>AllowDestructiveSql</c>; then <see cref="Ask"/>.</summary>
    Forbid = 2
}
