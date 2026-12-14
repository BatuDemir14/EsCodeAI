namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>C# via the tree-sitter <c>c-sharp</c> grammar.</summary>
internal sealed class CSharpSymbolExtractor : TreeSitterSymbolExtractor
{
    private static readonly Dictionary<string, string> Declarations = new(StringComparer.Ordinal)
    {
        ["class_declaration"] = "class",
        ["interface_declaration"] = "interface",
        ["struct_declaration"] = "struct",
        ["record_declaration"] = "record",
        ["record_struct_declaration"] = "record",
        ["enum_declaration"] = "enum",
        ["delegate_declaration"] = "delegate",
        ["method_declaration"] = "method",
        ["constructor_declaration"] = "constructor",
        ["local_function_statement"] = "function",
        ["property_declaration"] = "property"
    };

    private static readonly HashSet<string> TypeNameNodes = new(StringComparer.Ordinal)
    {
        "identifier", "generic_name", "qualified_name"
    };

    private static readonly HashSet<string> NotTypes = new(StringComparer.Ordinal) { "var", "dynamic", "nameof" };

    public override string Language => "csharp";

    public override IReadOnlyCollection<string> Extensions { get; } = [".cs"];

    protected override string GrammarFor(string relativePath) => "c-sharp";

    protected override bool Visit(SyntaxWalk walk)
    {
        var type = walk.Type;
        if (Declarations.TryGetValue(type, out var kind))
        {
            walk.DeclareSymbol(kind);
            return true;
        }

        switch (type)
        {
            case "using_directive":
                AddUsing(walk);
                return false;

            case "invocation_expression":
                if (walk.Node.GetChildForField("function") is { } function)
                {
                    var callee = function.Type == "member_access_expression"
                        ? function.GetChildForField("name") is { } member ? walk.SimpleName(member) : string.Empty
                        : walk.SimpleName(function);
                    if (callee.Length > 0 && !NotTypes.Contains(callee)) walk.AddEdge(CodeEdgeKinds.Calls, callee);
                }

                return true;
        }

        if (TypeNameNodes.Contains(type))
        {
            var parent = walk.ParentType;
            if (parent == "base_list")
            {
                AddBase(walk);
            }
            else if (walk.Field is "type" or "returns" || parent is "type_argument_list" or "primary_constructor_base_type")
            {
                var name = walk.SimpleName(walk.Node);
                if (name.Length > 0 && !NotTypes.Contains(name))
                {
                    walk.AddEdge(
                        walk.AncestorType(2) == "base_list" ? CodeEdgeKinds.Inherits : CodeEdgeKinds.References,
                        name);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// C# does not say whether a base is a class or an interface. Every base of an interface is an
    /// inheritance; elsewhere a name following the <c>IName</c> convention counts as an implemented interface.
    /// </summary>
    private static void AddBase(SyntaxWalk walk)
    {
        var name = walk.SimpleName(walk.Node);
        if (name.Length == 0) return;

        bool declaredByInterface = walk.AncestorType(2) == "interface_declaration";
        bool looksLikeInterface = name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]);
        walk.AddEdge(
            !declaredByInterface && looksLikeInterface ? CodeEdgeKinds.Implements : CodeEdgeKinds.Inherits,
            name);
    }

    private static void AddUsing(SyntaxWalk walk)
    {
        var text = ExtractionSink.OneLine(walk.Text(walk.Node, 400), 400).TrimEnd(';').Trim();
        foreach (var prefix in new[] { "global ", "using ", "static ", "unsafe " })
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal)) text = text[prefix.Length..].TrimStart();
        }

        int alias = text.IndexOf('=');
        if (alias >= 0) text = text[(alias + 1)..].Trim();
        if (text.Length > 0) walk.AddEdge(CodeEdgeKinds.Imports, text);
    }
}
