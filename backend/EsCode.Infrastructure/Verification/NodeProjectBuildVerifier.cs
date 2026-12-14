using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Verification;

/// <summary>Installs dependencies if needed and runs the Node project's build/type-check as verification.</summary>
internal sealed class NodeProjectBuildVerifier
{
    private readonly VerificationCommandRunner _commandRunner;

    public NodeProjectBuildVerifier(VerificationCommandRunner commandRunner)
    {
        _commandRunner = commandRunner;
    }

    public async Task VerifyNodeProjectBuildAsync(
        string canonicalRoot,
        string nodeDir,
        string? sessionId,
        List<string> checkersUsed,
        List<string> deferredNotes,
        List<string> errors,
        CancellationToken ct)
    {
        var pkgPath = Path.Combine(nodeDir, "package.json");
        var tsConfigPath = Path.Combine(nodeDir, "tsconfig.json");
        bool hasBuildScript = false;
        bool hasDependencies = false;

        if (File.Exists(pkgPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(pkgPath, ct));
                if (doc.RootElement.TryGetProperty("scripts", out var scripts) &&
                    scripts.ValueKind == JsonValueKind.Object &&
                    scripts.TryGetProperty("build", out var buildProp) &&
                    buildProp.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(buildProp.GetString()))
                {
                    hasBuildScript = true;
                }

                if ((doc.RootElement.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object && deps.EnumerateObject().Any()) ||
                    (doc.RootElement.TryGetProperty("devDependencies", out var devDeps) && devDeps.ValueKind == JsonValueKind.Object && devDeps.EnumerateObject().Any()))
                {
                    hasDependencies = true;
                }
            }
            catch
            {
                // Handled by json-parse
            }
        }

        if (hasDependencies && !Directory.Exists(Path.Combine(nodeDir, "node_modules")))
        {
            var installRes = await _commandRunner.RunApprovedVerificationCommandAsync(
                nodeDir,
                "npm install --no-audit --no-fund",
                timeoutSeconds: 120,
                sessionId,
                deferredNotes,
                ct);
            if (installRes is null) return;

            checkersUsed.Add("npm-install");
            if (installRes.ExitCode != 0)
            {
                errors.Add(
                    $"npm install ({SourceStructureChecks.FormatRelDir(canonicalRoot, nodeDir)}) failed (exit {installRes.ExitCode}):\n" +
                    SourceStructureChecks.FirstLines(installRes.StdErr + "\n" + installRes.StdOut, 25));
                return;
            }
        }

        if (hasBuildScript)
        {
            var buildRes = await _commandRunner.RunApprovedVerificationCommandAsync(
                nodeDir,
                "npm run build",
                timeoutSeconds: 90,
                sessionId,
                deferredNotes,
                ct);
            if (buildRes is null) return;

            checkersUsed.Add("npm-build");
            if (buildRes.ExitCode != 0)
            {
                errors.Add(
                    $"npm run build ({SourceStructureChecks.FormatRelDir(canonicalRoot, nodeDir)}) failed (exit {buildRes.ExitCode}):\n" +
                    SourceStructureChecks.FirstLines(buildRes.StdOut + "\n" + buildRes.StdErr, 30));
            }
        }
        else if (File.Exists(tsConfigPath))
        {
            var tscRes = await _commandRunner.RunApprovedVerificationCommandAsync(
                nodeDir,
                "npx tsc --noEmit",
                timeoutSeconds: 45,
                sessionId,
                deferredNotes,
                ct);
            if (tscRes is null) return;

            checkersUsed.Add("tsc-noEmit");
            if (tscRes.ExitCode != 0)
            {
                errors.Add(
                    $"TypeScript check ({SourceStructureChecks.FormatRelDir(canonicalRoot, nodeDir)}) failed:\n" +
                    SourceStructureChecks.FirstLines(tscRes.StdOut + "\n" + tscRes.StdErr, 25));
            }
        }
    }
}
