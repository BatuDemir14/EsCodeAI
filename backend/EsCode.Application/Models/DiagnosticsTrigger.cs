namespace EsCode.Application.Models;

/// <summary>Who asks for a file to be synced to its language server.</summary>
public enum DiagnosticsTrigger
{
    /// <summary>The user opened or saved the file in the editor.</summary>
    Editor,

    /// <summary>The agent changed the file or asked for its diagnostics.</summary>
    Agent
}
