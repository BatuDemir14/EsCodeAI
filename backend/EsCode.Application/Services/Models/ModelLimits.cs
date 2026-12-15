namespace EsCode.Application.Services.Models;

/// <summary>Documented token limits of a model; <see cref="MaxOutputTokens"/> is null when the source states none.</summary>
public sealed record ModelLimits(int ContextWindow, int? MaxOutputTokens);
