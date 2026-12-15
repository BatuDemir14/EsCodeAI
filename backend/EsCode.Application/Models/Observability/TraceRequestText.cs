namespace EsCode.Application.Models.Observability;

/// <summary>The full request text of one model call, stored only when the user turned on "store full request text".</summary>
public sealed record TraceRequestText(string TraceId, int CallIndex, string Text);
