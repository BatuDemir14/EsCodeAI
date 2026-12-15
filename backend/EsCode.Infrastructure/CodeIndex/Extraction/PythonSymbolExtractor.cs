using TreeSitter;

namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>Python via the tree-sitter <c>python</c> grammar.</summary>
internal sealed class PythonSymbolExtractor : TreeSitterSymbolExtractor
{
    private static readonly HashSet<string> BuiltinTypes = new(StringComparer.Ordinal)
    {
        "int", "str", "float", "bool", "bytes", "None", "list", "dict", "set", "tuple", "object", "type",
        "List", "Dict", "Set", "Tuple", "Optional", "Union", "Any", "Callable", "Iterable", "Sequence"
    };

    public override string Language => "python";

    public override IReadOnlyCollection<string> Extensions { get; } = [".py", ".pyi"];

    protected override string GrammarFor(string relativePath) => "python";

    protected override bool Visit(SyntaxWalk walk)
    {
        var node = walk.Node;
        switch (walk.Type)
        {
            case "class_definition":
                walk.DeclareSymbol("class");
                return true;

            case "function_definition":
                walk.DeclareSymbol(walk.ContainerKind == "class" ? "method" : "function");
                return true;

            case "import_from_statement":
                if (node.GetChildForField("module_name") is { } module) AddImport(walk, module);
                return false;

            case "dotted_name" when walk.Field == "name" && IsImportName(walk):
                AddImport(walk, node);
                return false;

            case "call":
                if (node.GetChildForField("function") is { } function)
                {
                    var name = function.Type == "attribute"
                        ? function.GetChildForField("attribute") is { } attribute ? walk.SimpleName(attribute) : string.Empty
                        : function.Type == "identifier" ? walk.SimpleName(function) : string.Empty;
                    if (name.Length > 0) walk.AddEdge(CodeEdgeKinds.Calls, name);
                }

                return true;

            case "identifier":
            case "attribute":
                if (walk.ParentType == "argument_list" && walk.AncestorField(1) == "superclasses")
                {
                    var name = walk.SimpleName(node);
                    if (name.Length > 0) walk.AddEdge(CodeEdgeKinds.Inherits, name);
                    return false;
                }

                if (walk.Type == "identifier" && InsideTypeAnnotation(walk))
                {
                    var name = walk.Text(node);
                    if (!BuiltinTypes.Contains(name)) walk.AddEdge(CodeEdgeKinds.References, name);
                }

                return true;
        }

        return true;
    }

    private static bool IsImportName(SyntaxWalk walk) =>
        walk.ParentType == "import_statement" ||
        (walk.ParentType == "aliased_import" && walk.AncestorType(2) == "import_statement");

    private static bool InsideTypeAnnotation(SyntaxWalk walk)
    {
        for (int up = 1; up <= 6; up++)
        {
            var ancestor = walk.AncestorType(up);
            if (ancestor is null) return false;
            if (ancestor == "type") return true;
        }

        return false;
    }

    private static void AddImport(SyntaxWalk walk, Node module)
    {
        var name = walk.Text(module, 400).Trim();
        if (name.Length == 0) return;
        walk.AddEdge(CodeEdgeKinds.Imports, name, ImportPaths.PythonImportKey(walk.RelativePath, name));
    }
}
