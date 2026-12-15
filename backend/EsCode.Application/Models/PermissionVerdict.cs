namespace EsCode.Application.Models;

/// <summary>The permission evaluator's answer about one proposed action (issue #55).</summary>
public enum PermissionVerdict
{
    /// <summary>No usable answer: no evaluator configured, an error, a timeout or an answer outside the schema. Asks.</summary>
    Unavailable = 0,

    /// <summary>Needed for the user's request and harmless: the only verdict that can skip a question.</summary>
    InScopeSafe = 1,

    /// <summary>Not needed for the user's request: asked.</summary>
    OutOfScope = 2,

    /// <summary>Possibly harmful, or the evaluator is unsure: asked.</summary>
    Risky = 3
}
