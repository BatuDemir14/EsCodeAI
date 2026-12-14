namespace EsCode.Application.Models.Observability;

/// <summary>
/// One part of what a model request carried, in tokens (estimated with the app's token estimator and, when the
/// provider reported the real input size, scaled so the parts add up to it).
/// </summary>
/// <param name="Key">Stable key, one of <see cref="ContextComponentKeys"/>.</param>
/// <param name="Tokens">Tokens of this part.</param>
/// <param name="Cacheable">
/// True for parts that are identical on every turn of the session (the cacheable prefix: stable system prompt,
/// project rules, code index map, tool definitions, summary, earlier messages); false for parts of this turn only.
/// </param>
public sealed record ContextComponent(string Key, int Tokens, bool Cacheable);
