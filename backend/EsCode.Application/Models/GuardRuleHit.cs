namespace EsCode.Application.Models;

/// <summary>
/// One protection rule that stopped a tool call from running on its own (issue #52): an edit that touches protected
/// content, or a terminal command that deletes, moves or overwrites files.
/// </summary>
/// <param name="Rule">Stable machine-readable code, e.g. <c>manifest-identity</c> or <c>terminal-delete</c>.</param>
/// <param name="Text">What the rule protects, in Turkish, as shown to the user.</param>
/// <param name="Details">What exactly triggered it, e.g. <c>name: "shop" → "cart"</c> or <c>rm -rf src</c>.</param>
public sealed record GuardRuleHit(string Rule, string Text, IReadOnlyList<string> Details);
