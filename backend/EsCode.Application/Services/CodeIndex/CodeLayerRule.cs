namespace EsCode.Application.Services.CodeIndex;

/// <summary>
/// One classification rule: locations matching <paramref name="Pattern"/> belong to <paramref name="Layer"/>.
/// Project and directory patterns ignore case, file name patterns do not (<c>*Tests.cs</c> must not match
/// <c>Contests.cs</c>); <c>*</c> stands for any run of characters inside one name.
/// </summary>
public sealed record CodeLayerRule(string Layer, CodeLayerRuleKind Kind, string Pattern)
{
    /// <summary>How the rule is named in results, e.g. <c>project *.Api</c>.</summary>
    public string Describe() => Kind switch
    {
        CodeLayerRuleKind.Project => $"project {Pattern}",
        CodeLayerRuleKind.Directory => $"directory {Pattern}",
        _ => $"file name {Pattern}"
    };
}
