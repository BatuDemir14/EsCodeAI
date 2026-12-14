namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>Kinds of edges stored in the code index.</summary>
internal static class CodeEdgeKinds
{
    public const string Imports = "imports";
    public const string Defines = "defines";
    public const string Calls = "calls";
    public const string Inherits = "inherits";
    public const string Implements = "implements";

    /// <summary>A type or component used by name (parameter type, field type, generic argument, JSX element).</summary>
    public const string References = "references";
}
