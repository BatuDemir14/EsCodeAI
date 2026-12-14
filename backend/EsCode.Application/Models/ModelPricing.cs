namespace EsCode.Application.Models;

/// <summary>Prices of one model in USD per million tokens. The cache prices fall back to the input price when null.</summary>
public sealed record ModelPricing(
    decimal InputPerMTok,
    decimal OutputPerMTok,
    decimal? CachedInputPerMTok = null,
    decimal? CacheWriteInputPerMTok = null);
