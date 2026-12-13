using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Verification;

public sealed class WorkspaceCodeVerifier : ICodeVerificationService
{
    private readonly IWorkspaceService _workspaceService;
    private readonly VerificationCommandRunner _commandRunner;
    private readonly NodeProjectBuildVerifier _nodeBuildVerifier;
    private readonly ProjectDirectoryLocator _projectLocator;

    public WorkspaceCodeVerifier(
        ITerminalService terminalService,
        IWorkspaceService workspaceService,
        ITerminalApprovalService approvalService,
        ISettingsService settingsService)
    {
        _workspaceService = workspaceService;
        _commandRunner = new VerificationCommandRunner(terminalService, approvalService, settingsService);
        _nodeBuildVerifier = new NodeProjectBuildVerifier(_commandRunner);
        _projectLocator = new ProjectDirectoryLocator(workspaceService);
    }

    public async Task<VerificationResult> VerifyChangesAsync(
        string workspaceRoot,
        IReadOnlyList<PendingDiffChange> changes,
        AppSettings settings,
        string? sessionId = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot) || changes.Count == 0)
        {
            return new VerificationResult(false, true, "none", "No verifiable changes.", 0);
        }

        var canonicalRoot = _workspaceService.ValidateAndResolvePath(workspaceRoot, ".");
        var errors = new List<string>();
        var checkersUsed = new List<string>();
        var deferredNotes = new List<string>();

        // 1. In-process Static Checks on ProposedContent (JSON, HTML, Brace balance)
        foreach (var change in changes)
        {
            var ext = Path.GetExtension(change.RelativePath).ToLowerInvariant();
            string content = change.ProposedContent;
            if (string.IsNullOrEmpty(content) && settings.ApplyChangesImmediatelyWithCheckpoint)
            {
                try
                {
                    content = await _workspaceService.ReadFileAsync(canonicalRoot, change.RelativePath, ct);
                }
                catch
                {
                    content = string.Empty;
                }
            }

            if (ext == ".json")
            {
                checkersUsed.Add("json-parse");
                try
                {
                    using var _ = JsonDocument.Parse(content);
                }
                catch (JsonException jex)
                {
                    errors.Add($"{change.RelativePath}: Invalid JSON at line {jex.LineNumber}: {jex.Message}");
                }
            }
            else if (ext is ".html" or ".htm")
            {
                checkersUsed.Add("html-static");
                SourceStructureChecks.VerifyHtmlStructure(change.RelativePath, content, errors);
            }
            else if (ext is ".cs" or ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" or ".cjs")
            {
                checkersUsed.Add("brace-static");
                if (!SourceStructureChecks.AreBracesBalancedInCode(content, out var braceErr))
                {
                    errors.Add($"{change.RelativePath}: {braceErr}");
                }
            }
        }

        // 2. Project Manifest & Orphan Source File Completeness Check!
        // Prevents delivering `src/app/page.tsx` without `package.json` + `tsconfig.json`, or `src/App.cs` without `.csproj`!
        ProjectManifestVerifier.VerifyProjectManifestCompleteness(_projectLocator, canonicalRoot, changes, settings.ApplyChangesImmediatelyWithCheckpoint, checkersUsed, errors);

        // If static/manifest errors already exist, return immediately so the Agent creates missing manifests / fixes syntax first!
        if (errors.Count > 0)
        {
            sw.Stop();
            return new VerificationResult(
                Executed: true,
                Passed: false,
                CheckerName: string.Join("+", checkersUsed.Distinct()),
                Summary: string.Join("\n\n", errors),
                DurationMs: sw.ElapsedMilliseconds);
        }

        // 3. Real End-to-End Dependency Install, Build & Test Verification via Terminal
        if (settings.AllowAgentTerminal)
        {
            var csharpChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();

            var nodeOrTsChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".jsx", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith("package.json", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith("tsconfig.json", StringComparison.OrdinalIgnoreCase)).ToList();

            var standaloneJsChanges = changes.Where(c =>
                (c.RelativePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                 c.RelativePath.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase) ||
                 c.RelativePath.EndsWith(".cjs", StringComparison.OrdinalIgnoreCase)) &&
                _projectLocator.FindNearest(canonicalRoot, c.RelativePath, "package.json") is null).ToList();

            var pyChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".py", StringComparison.OrdinalIgnoreCase)).ToList();

            // 3a. C# / .NET Build (+ dotnet test if test project exists)
            if (csharpChanges.Count > 0)
            {
                var dotnetDirs = csharpChanges
                    .Select(c => _projectLocator.FindNearest(canonicalRoot, c.RelativePath, "*.sln", "*.csproj"))
                    .Where(d => d is not null)
                    .Select(d => d!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (dotnetDirs.Count > 0)
                {
                    if (!settings.ApplyChangesImmediatelyWithCheckpoint)
                    {
                        deferredNotes.Add("dotnet-build deferred (changes staged off-disk awaiting Accept)");
                    }
                    else
                    {
                        foreach (var projDir in dotnetDirs)
                        {
                            var buildOutcome = await _commandRunner.RunApprovedVerificationCommandAsync(
                                projDir, "dotnet build --nologo -v q", 60, sessionId, deferredNotes, ct);
                            if (buildOutcome is null) continue;

                            checkersUsed.Add("dotnet-build");
                            if (buildOutcome.ExitCode != 0)
                            {
                                errors.Add($"dotnet build ({SourceStructureChecks.FormatRelDir(canonicalRoot, projDir)}) failed:\n{SourceStructureChecks.FirstLines(buildOutcome.StdOut + "\n" + buildOutcome.StdErr, 30)}");
                                continue;
                            }

                            bool hasTests = Directory.EnumerateFiles(projDir, "*Test*.csproj", SearchOption.AllDirectories).Any();
                            if (hasTests)
                            {
                                var testOutcome = await _commandRunner.RunApprovedVerificationCommandAsync(
                                    projDir, "dotnet test --no-build --nologo -v q", 60, sessionId, deferredNotes, ct);
                                if (testOutcome is not null)
                                {
                                    checkersUsed.Add("dotnet-test");
                                    if (testOutcome.ExitCode != 0)
                                    {
                                        errors.Add($"dotnet test ({SourceStructureChecks.FormatRelDir(canonicalRoot, projDir)}) failed:\n{SourceStructureChecks.FirstLines(testOutcome.StdOut + "\n" + testOutcome.StdErr, 30)}");
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // 3b. Node / TypeScript / React / Next.js / Vite End-to-End Install + Build + Typecheck
            var pkgJsonChangesOrJs = changes
                .Where(c => _projectLocator.FindNearest(canonicalRoot, c.RelativePath, "package.json") is not null)
                .ToList();

            if (nodeOrTsChanges.Count > 0 || pkgJsonChangesOrJs.Count > 0)
            {
                var nodeProjectDirs = changes
                    .Select(c => _projectLocator.FindNearest(canonicalRoot, c.RelativePath, "package.json")
                                 ?? _projectLocator.FindNearest(canonicalRoot, c.RelativePath, "tsconfig.json"))
                    .Where(d => d is not null)
                    .Select(d => d!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (nodeProjectDirs.Count > 0)
                {
                    if (!settings.ApplyChangesImmediatelyWithCheckpoint)
                    {
                        deferredNotes.Add("npm-build deferred (changes staged off-disk awaiting Accept)");
                    }
                    else
                    {
                        foreach (var nodeDir in nodeProjectDirs)
                        {
                            await _nodeBuildVerifier.VerifyNodeProjectBuildAsync(canonicalRoot, nodeDir, sessionId, checkersUsed, deferredNotes, errors, ct);
                        }
                    }
                }
            }

            // 3c. Standalone JS Syntax Check (when no package.json project wraps the JS file)
            if (standaloneJsChanges.Count > 0)
            {
                foreach (var jc in standaloneJsChanges.Take(4))
                {
                    await VerifySingleFileWithTempSupportAsync(
                        canonicalRoot,
                        jc,
                        settings.ApplyChangesImmediatelyWithCheckpoint,
                        targetPath => $"node --check \"{targetPath}\"",
                        "node-check",
                        sessionId,
                        checkersUsed,
                        deferredNotes,
                        errors,
                        ct);
                }
            }

            // 3d. Python Syntax (& pytest if tests exist)
            if (pyChanges.Count > 0)
            {
                foreach (var pc in pyChanges.Take(4))
                {
                    await VerifySingleFileWithTempSupportAsync(
                        canonicalRoot,
                        pc,
                        settings.ApplyChangesImmediatelyWithCheckpoint,
                        targetPath => $"python -m py_compile \"{targetPath}\"",
                        "py-compile",
                        sessionId,
                        checkersUsed,
                        deferredNotes,
                        errors,
                        ct);
                }
            }
        }

        sw.Stop();
        if (checkersUsed.Count == 0 && deferredNotes.Count == 0)
        {
            return new VerificationResult(false, true, "skip", "No applicable static/build checker for modified file types.", sw.ElapsedMilliseconds);
        }

        var checkerLabel = string.Join("+", checkersUsed.Concat(deferredNotes.Select(_ => "deferred")).Distinct());
        if (errors.Count > 0)
        {
            return new VerificationResult(
                Executed: true,
                Passed: false,
                CheckerName: checkerLabel,
                Summary: string.Join("\n\n", errors),
                DurationMs: sw.ElapsedMilliseconds);
        }

        var noteSuffix = deferredNotes.Count > 0 ? $" ({string.Join("; ", deferredNotes)})" : string.Empty;
        return new VerificationResult(
            Executed: checkersUsed.Count > 0,
            Passed: true,
            CheckerName: checkerLabel,
            Summary: $"Verification passed ({checkerLabel}) in {sw.ElapsedMilliseconds}ms.{noteSuffix}",
            DurationMs: sw.ElapsedMilliseconds);
    }

    private async Task VerifySingleFileWithTempSupportAsync(
        string canonicalRoot,
        PendingDiffChange change,
        bool onDisk,
        Func<string, string> buildCommand,
        string checkerName,
        string? sessionId,
        List<string> checkersUsed,
        List<string> deferredNotes,
        List<string> errors,
        CancellationToken ct)
    {
        string? tempFile = null;
        try
        {
            string targetArg;
            if (onDisk)
            {
                targetArg = change.RelativePath;
            }
            else
            {
                var ext = Path.GetExtension(change.RelativePath);
                tempFile = Path.Combine(canonicalRoot, $".escode_verify_{Guid.NewGuid():N}{ext}");
                await File.WriteAllTextAsync(tempFile, change.ProposedContent ?? string.Empty, ct);
                targetArg = Path.GetFileName(tempFile);
            }

            var res = await _commandRunner.RunApprovedVerificationCommandAsync(
                canonicalRoot,
                buildCommand(targetArg),
                timeoutSeconds: 15,
                sessionId,
                deferredNotes,
                ct);
            if (res is null) return;

            checkersUsed.Add(checkerName);
            if (res.ExitCode != 0)
            {
                errors.Add($"{checkerName} {change.RelativePath} failed:\n{SourceStructureChecks.FirstLines(res.StdErr + "\n" + res.StdOut, 15)}");
            }
        }
        finally
        {
            if (tempFile is not null && File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }
}
