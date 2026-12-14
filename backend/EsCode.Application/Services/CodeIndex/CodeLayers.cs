namespace EsCode.Application.Services.CodeIndex;

/// <summary>The layers a file can be classified into, in the order they are shown.</summary>
public static class CodeLayers
{
    public const string Ui = "ui";
    public const string Api = "api";
    public const string Application = "application";
    public const string Domain = "domain";
    public const string Infrastructure = "infrastructure";
    public const string Tests = "tests";
    public const string Other = "other";

    /// <summary>Display order: from the user-facing side down to storage, tests and unclassified last.</summary>
    public static IReadOnlyList<string> Ordered { get; } = [Ui, Api, Application, Domain, Infrastructure, Tests, Other];

    public static string Label(string layer) => layer switch
    {
        Ui => "UI",
        Api => "API",
        Application => "Application",
        Domain => "Domain",
        Infrastructure => "Infrastructure",
        Tests => "Tests",
        _ => "Other"
    };
}
