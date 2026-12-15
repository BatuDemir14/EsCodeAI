namespace EsCode.Infrastructure.LanguageServers;

/// <summary>A file synced to a server: its latest text and version.</summary>
internal sealed class LanguageServerDocument(string relativePath, string uri, string languageId)
{
    public string RelativePath { get; } = relativePath;
    public string Uri { get; } = uri;
    public string LanguageId { get; } = languageId;
    public string Text { get; set; } = string.Empty;
    public int Version { get; set; }
    public bool OpenOnServer { get; set; }
}
