namespace EsCode.Application.Models;

/// <summary>Severity names of <see cref="DiagnosticEntry"/>, ordered from most to least severe.</summary>
public static class DiagnosticSeverities
{
    public const string Error = "error";
    public const string Warning = "warning";
    public const string Information = "information";
    public const string Hint = "hint";

    /// <summary>Maps the LSP <c>DiagnosticSeverity</c> number (1-4); a missing value counts as an error, as the protocol says.</summary>
    public static string FromLsp(int? severity) => severity switch
    {
        2 => Warning,
        3 => Information,
        4 => Hint,
        _ => Error
    };

    /// <summary>Sort key: errors first.</summary>
    public static int Rank(string severity) => severity switch
    {
        Error => 0,
        Warning => 1,
        Information => 2,
        _ => 3
    };
}
