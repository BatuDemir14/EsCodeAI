using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Observability;

/// <summary>The retention settings of turn traces, clamped to their allowed ranges.</summary>
public static class TraceRetention
{
    public const int MinDays = 1;
    public const int MaxDays = 365;
    public const int MinMegabytes = 5;
    public const int MaxMegabytes = 1000;

    public static int Days(AppSettings settings) => Math.Clamp(settings.TraceRetentionDays, MinDays, MaxDays);

    public static long MaxBytes(AppSettings settings) =>
        Math.Clamp(settings.TraceMaxStorageMb, MinMegabytes, MaxMegabytes) * 1024L * 1024L;
}
