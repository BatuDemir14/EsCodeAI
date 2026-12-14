namespace EsCode.Infrastructure.CodeIndex.Graph;

/// <summary>A file of one of the roots, as an end of a link.</summary>
internal sealed record GraphFileRef(GraphRoot Root, long FileId, string Path, string Language)
{
    public (int Root, long FileId) Key => (Root.Index, FileId);
}
