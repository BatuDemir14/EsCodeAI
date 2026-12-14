namespace EsCode.Infrastructure.LanguageServers;

/// <summary>Why a file was not sent to a language server (shown to the model by get_diagnostics).</summary>
public static class LanguageServerSkipReasons
{
    public const string ModeMayNotStart =
        "the active mode may not start language servers (they run project code, like a build); only servers that are already running are used";

    public const string ApprovalRequired =
        "starting the language server needs the user's approval (it runs project code, like a build); the user can start it from the Problems panel";

    public const string NotInstalled = "the language server is not installed";
    public const string Failed = "the language server failed";
}
