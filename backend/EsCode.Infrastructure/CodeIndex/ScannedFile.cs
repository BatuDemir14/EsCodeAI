namespace EsCode.Infrastructure.CodeIndex;

/// <summary>A file that qualifies for the index: path inside the root (<c>/</c> separators), size and write time.</summary>
internal sealed record ScannedFile(string RelativePath, string FullPath, long Size, long ModifiedTicks);
