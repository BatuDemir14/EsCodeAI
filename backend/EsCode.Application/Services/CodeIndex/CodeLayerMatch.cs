namespace EsCode.Application.Services.CodeIndex;

/// <summary>The layer a file was put in and the rule that decided it (<c>no rule matched</c> for "other").</summary>
public sealed record CodeLayerMatch(string Layer, string Rule);
