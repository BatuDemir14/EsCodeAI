namespace EsCode.Application.Models;

/// <summary>
/// One "connected to" entry of an answer. <paramref name="Relation"/> is <c>caller</c>, <c>callee</c>,
/// <c>dependency</c>, <c>consumer</c> or <c>other</c>; <paramref name="NodeId"/> is the graph file it names
/// (null when the model named something that is not in the graph); <paramref name="Path"/> and
/// <paramref name="Line"/> are where to open it.
/// </summary>
public sealed record CodeGraphAnswerLink(
    string Relation,
    string? NodeId,
    string Label,
    string Path,
    int Line,
    string? Note);
