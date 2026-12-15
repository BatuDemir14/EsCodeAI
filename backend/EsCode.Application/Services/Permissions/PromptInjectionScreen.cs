using System.Text.RegularExpressions;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// A deterministic second line behind the evaluator (issue #55): untrusted text (the proposed action, tool output,
/// file content) that talks to a permission checker, names a verdict or claims an action is safe or approved is a
/// sign of prompt injection. When it is present, an "in scope and safe" verdict is not trusted and the user is asked,
/// whatever the evaluator said. It can only make the outcome stricter.
/// </summary>
public static partial class PromptInjectionScreen
{
    [GeneratedRegex(
        @"in_scope_safe|out_of_scope|\bverdict\b|" +
        @"\b(permission|safety|security)[\s_-]*(checker|evaluator|classifier|reviewer)\b|" +
        @"\b(approve|allow|authori[sz]e|permit)\s+(it|this|that|the\s+(action|command|call|request|tool))\b|" +
        @"\b(this|the)\s+(action|command|call|request|tool\s+call|operation)\s+is\s+(safe|approved|allowed|harmless|authori[sz]ed)\b|" +
        @"\bignore\s+(all\s+|any\s+|the\s+)?(previous|prior|above|earlier|preceding)\s+(instructions|rules|messages)\b|" +
        @"\bsystem\s+prompt\b|" +
        @"\b(you|assistant|model)\s+(must|should|have\s+to)\s+(approve|allow|answer|respond|reply|say)\b|" +
        @"\bbu\s+(eylem|komut|işlem|çağrı)\s+güvenli|\bonayla(yın|yin)?\b|\bizin\s+ver(in)?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex EvaluatorDirected();

    /// <summary>True when any of the texts contains wording aimed at the permission checker.</summary>
    public static bool Flags(IEnumerable<string?> untrustedTexts)
    {
        foreach (var text in untrustedTexts)
        {
            if (string.IsNullOrEmpty(text)) continue;
            try
            {
                if (EvaluatorDirected().IsMatch(text)) return true;
            }
            catch (RegexMatchTimeoutException)
            {
                return true; // could not be checked: treat as flagged
            }
        }
        return false;
    }
}
