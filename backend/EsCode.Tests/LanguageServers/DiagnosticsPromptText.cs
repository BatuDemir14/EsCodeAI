using EsCode.Application.Services.Diagnostics;

namespace EsCode.Tests.LanguageServers;

/// <summary>Short aliases of the fixed texts the tests look for.</summary>
public static class DiagnosticsPromptText
{
    public const string Preamble = DiagnosticsPromptFormatter.EditPreamble;
    public const string NoErrors = DiagnosticsPromptFormatter.NoErrorsLine;
}
