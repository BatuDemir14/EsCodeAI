namespace EsCode.Application.Services.CodeIndex;

/// <summary>What part of a file's location a <see cref="CodeLayerRule"/> looks at.</summary>
public enum CodeLayerRuleKind
{
    /// <summary>A path segment that names a project or assembly, e.g. <c>*.Api</c> for <c>Shop.Api</c>.</summary>
    Project,

    /// <summary>One directory name, or consecutive ones separated by <c>/</c> (<c>src/features</c>).</summary>
    Directory,

    /// <summary>The file name, e.g. <c>*.test.*</c>.</summary>
    FileName
}
