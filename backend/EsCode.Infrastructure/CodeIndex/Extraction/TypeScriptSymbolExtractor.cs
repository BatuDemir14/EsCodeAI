using TreeSitter;

namespace EsCode.Infrastructure.CodeIndex.Extraction;

/// <summary>TypeScript, TSX and JavaScript via the tree-sitter <c>typescript</c>, <c>tsx</c> and <c>javascript</c> grammars.</summary>
internal sealed class TypeScriptSymbolExtractor : TreeSitterSymbolExtractor
{
    private static readonly Dictionary<string, string> Declarations = new(StringComparer.Ordinal)
    {
        ["class_declaration"] = "class",
        ["abstract_class_declaration"] = "class",
        ["interface_declaration"] = "interface",
        ["function_declaration"] = "function",
        ["generator_function_declaration"] = "function",
        ["function_signature"] = "function",
        ["method_definition"] = "method",
        ["method_signature"] = "method",
        ["abstract_method_signature"] = "method",
        ["type_alias_declaration"] = "type",
        ["enum_declaration"] = "enum"
    };

    private static readonly HashSet<string> FunctionValues = new(StringComparer.Ordinal)
    {
        "arrow_function", "function_expression", "function", "generator_function"
    };

    private readonly string _language;

    public TypeScriptSymbolExtractor(string language, IReadOnlyCollection<string> extensions)
    {
        _language = language;
        Extensions = extensions;
    }

    public override string Language => _language;

    public override IReadOnlyCollection<string> Extensions { get; }

    public static TypeScriptSymbolExtractor TypeScript() => new("typescript", [".ts", ".tsx", ".mts", ".cts"]);

    public static TypeScriptSymbolExtractor JavaScript() => new("javascript", [".js", ".jsx", ".mjs", ".cjs"]);

    protected override string GrammarFor(string relativePath)
    {
        if (_language == "javascript") return "javascript";
        return relativePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ? "tsx" : "typescript";
    }

    protected override bool Visit(SyntaxWalk walk)
    {
        var type = walk.Type;
        var node = walk.Node;
        if (Declarations.TryGetValue(type, out var kind))
        {
            walk.DeclareSymbol(kind);
            return true;
        }

        var parent = walk.ParentType;
        switch (type)
        {
            case "variable_declarator":
                DeclareVariable(walk);
                return true;

            case "public_field_definition":
            case "field_definition":
            case "pair":
                DeclareFunctionMember(walk);
                return true;

            case "import_statement":
            case "export_statement":
                if (node.GetChildForField("source") is { } source) AddImport(walk, source);
                return type == "export_statement";

            case "call_expression":
                AddCall(walk);
                return true;

            case "new_expression":
                if (node.GetChildForField("constructor") is { } constructor)
                {
                    var name = walk.SimpleName(constructor);
                    if (name.Length > 0) walk.AddEdge(CodeEdgeKinds.Calls, name);
                }

                return true;

            case "jsx_opening_element":
            case "jsx_self_closing_element":
                if (node.GetChildForField("name") is { } element)
                {
                    var name = walk.SimpleName(element);
                    if (name.Length > 0 && char.IsUpper(name[0])) walk.AddEdge(CodeEdgeKinds.References, name);
                }

                return true;
        }

        if (parent is "extends_clause" or "extends_type_clause" or "implements_clause" or "class_heritage")
        {
            if (type is "extends_clause" or "implements_clause" or "type_arguments") return true;
            var name = walk.SimpleName(node);
            if (name.Length > 0)
            {
                walk.AddEdge(parent == "implements_clause" ? CodeEdgeKinds.Implements : CodeEdgeKinds.Inherits, name);
            }

            return type != "type_identifier" && type != "identifier";
        }

        if (type == "type_identifier" && !(walk.Field == "name" && parent != "generic_type"))
        {
            walk.AddEdge(CodeEdgeKinds.References, walk.Text(node));
        }

        return true;
    }

    /// <summary><c>const f = () =&gt; …</c> is a function; any other top-level binding is a variable.</summary>
    private static void DeclareVariable(SyntaxWalk walk)
    {
        var name = walk.Node.GetChildForField("name");
        if (name is null || name.Type != "identifier") return;

        var value = walk.Node.GetChildForField("value");
        if (value is not null && FunctionValues.Contains(value.Type))
        {
            walk.DeclareSymbol("function", name, value.GetChildForField("body"));
        }
        else if (walk.AncestorType(2) is "program" or "export_statement")
        {
            walk.DeclareSymbol("variable", name, value);
        }
    }

    /// <summary>A class field or object property whose value is a function: <c>save = async () =&gt; …</c>, <c>{ load: () =&gt; … }</c>.</summary>
    private static void DeclareFunctionMember(SyntaxWalk walk)
    {
        var value = walk.Node.GetChildForField("value");
        if (value is null || !FunctionValues.Contains(value.Type)) return;

        var name = walk.Node.GetChildForField("name") ?? walk.Node.GetChildForField("property") ?? walk.Node.GetChildForField("key");
        if (name is null || name.Type is not ("property_identifier" or "identifier")) return;
        walk.DeclareSymbol(walk.ContainerKind == "class" ? "method" : "function", name, value.GetChildForField("body"));
    }

    private static void AddCall(SyntaxWalk walk)
    {
        var function = walk.Node.GetChildForField("function");
        if (function is null) return;

        if (function.Type == "identifier" && walk.Text(function, 16) == "require")
        {
            var argument = walk.Node.GetChildForField("arguments")?.FirstNamedChild;
            if (argument is not null && argument.Type == "string") AddImport(walk, argument);
            return;
        }

        var name = function.Type == "member_expression"
            ? function.GetChildForField("property") is { } property ? walk.SimpleName(property) : string.Empty
            : function.Type == "identifier" ? walk.SimpleName(function) : string.Empty;
        if (name.Length > 0) walk.AddEdge(CodeEdgeKinds.Calls, name);
    }

    private static void AddImport(SyntaxWalk walk, Node source)
    {
        var specifier = walk.Text(source, 400).Trim().Trim('"', '\'', '`');
        if (specifier.Length == 0) return;
        walk.AddEdge(CodeEdgeKinds.Imports, specifier, ImportPaths.ScriptImportKey(walk.RelativePath, specifier));
    }
}
