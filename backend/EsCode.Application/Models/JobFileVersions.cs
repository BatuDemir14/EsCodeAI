namespace EsCode.Application.Models;

/// <summary>A file at the job's base commit and at the tip of its branch (null when it does not exist there).</summary>
public sealed record JobFileVersions(string Path, string? Original, string? Modified, bool TooLarge = false);
