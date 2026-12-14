namespace EsCode.Application.Models;

/// <summary>
/// Outcome of one indexing run: files seen on disk, files actually (re)processed because their content
/// changed, files removed from the index because they are gone, and the wall-clock time.
/// </summary>
public sealed record CodeIndexRunResult(int ScannedFiles, int ProcessedFiles, int RemovedFiles, long ElapsedMs);
