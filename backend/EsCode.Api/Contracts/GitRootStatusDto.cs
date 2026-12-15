using EsCode.Domain.Models;

namespace EsCode.Api.Contracts;

/// <summary>Git state of one workspace root. A root that is not a repository has <c>IsRepo = false</c> and no changes.</summary>
public sealed record GitRootStatusDto(
    string RootId,
    string RootName,
    string RootPath,
    bool IsRepo,
    string Branch,
    int Ahead,
    int Behind,
    List<GitChangedFile> Changes,
    List<string> Branches,
    List<GitCommitSummary> RecentCommits,
    string RemoteUrl);
