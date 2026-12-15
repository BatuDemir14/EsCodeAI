using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Verification;

/// <summary>Walks up from a changed file to the closest directory that holds a project manifest.</summary>
internal sealed class ProjectDirectoryLocator
{
    private readonly IWorkspaceService _workspaceService;

    public ProjectDirectoryLocator(IWorkspaceService workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public string? FindNearest(string canonicalRoot, string relativeFilePath, params string[] patterns)
    {
        var fullFile = _workspaceService.ValidateAndResolvePath(canonicalRoot, relativeFilePath);
        var currentDir = Directory.Exists(fullFile) ? fullFile : Path.GetDirectoryName(fullFile);

        while (!string.IsNullOrWhiteSpace(currentDir) &&
               currentDir.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var pat in patterns)
            {
                try
                {
                    if (Directory.EnumerateFiles(currentDir, pat, SearchOption.TopDirectoryOnly).Any())
                    {
                        return currentDir;
                    }
                }
                catch
                {
                    // Ignore directory error
                }
            }

            if (string.Equals(currentDir, canonicalRoot, StringComparison.OrdinalIgnoreCase))
                break;

            currentDir = Path.GetDirectoryName(currentDir);
        }

        return null;
    }
}
