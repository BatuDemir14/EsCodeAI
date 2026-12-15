using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Guards;

/// <summary>When an edit counts as a large deletion (issue #52).</summary>
/// <param name="MaxRemovedLines">More removed lines than this in one edit ask first.</param>
/// <param name="MaxRemovedPercent">Removing more than this share of the file's lines asks first (from <see cref="MinLinesForPercentRule"/> removed lines up).</param>
public sealed record EditGuardThresholds(int MaxRemovedLines, int MaxRemovedPercent)
{
    /// <summary>The percent rule ignores edits that remove fewer lines than this, so fixing 2 lines of a 3-line file never asks.</summary>
    public const int MinLinesForPercentRule = 5;

    public static EditGuardThresholds Default { get; } = new(30, 40);

    public static EditGuardThresholds From(AppSettings settings) => new(
        Math.Clamp(settings.LargeDeletionLineThreshold, 1, 100_000),
        Math.Clamp(settings.LargeDeletionPercentThreshold, 1, 100));
}
