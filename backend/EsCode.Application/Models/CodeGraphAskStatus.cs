namespace EsCode.Application.Models;

/// <summary>Outcome of a graph question. Everything but <see cref="Ok"/> carries a Turkish message saying what to do.</summary>
public static class CodeGraphAskStatus
{
    public const string Ok = "ok";

    /// <summary>Neither a selected file nor a search names where the graph starts.</summary>
    public const string NoFocus = "no-focus";

    /// <summary>The workspace has no code index yet ("İndeksle").</summary>
    public const string NotIndexed = "not-indexed";

    /// <summary>The search matches no file of the index.</summary>
    public const string NoMatch = "no-match";

    /// <summary>No enabled provider or no model ("Model Studio'yu aç").</summary>
    public const string NoModel = "no-model";

    /// <summary>The provider could not be reached or did not answer in time ("Model Studio'yu aç").</summary>
    public const string ModelOffline = "model-offline";

    /// <summary>The provider refused the call (key, quota, context size…).</summary>
    public const string ModelError = "model-error";
}
