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
    private readonly ITerminalService _terminalService;
    private readonly IWorkspaceService _workspaceService;
    private readonly ITerminalApprovalService _approvalService;
    private readonly ISettingsService _settingsService;

    private static readonly Regex ScriptBlockRegex = new(
        @"<script\b[^>]*>([\s\S]*?)</script>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex JsImportPackageRegex = new(
        @"(?:from\s+|import\s*\(\s*|require\s*\(\s*)[""']([a-zA-Z0-9@][a-zA-Z0-9._\-/]*)[""']",
        RegexOptions.Compiled);

    private static readonly HashSet<string> BuiltInNodeModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "fs", "fs/promises", "path", "os", "http", "https", "url", "util", "crypto", "stream", "events",
        "child_process", "net", "tls", "zlib", "assert", "buffer", "querystring", "readline", "worker_threads"
    };

    public WorkspaceCodeVerifier(
        ITerminalService terminalService,
        IWorkspaceService workspaceService,
        ITerminalApprovalService approvalService,
        ISettingsService settingsService)
    {
        _terminalService = terminalService;
        _workspaceService = workspaceService;
        _approvalService = approvalService;
        _settingsService = settingsService;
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
                VerifyHtmlStructure(change.RelativePath, content, errors);
            }
            else if (ext is ".cs" or ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" or ".cjs")
            {
                checkersUsed.Add("brace-static");
                if (!AreBracesBalancedInCode(content, out var braceErr))
                {
                    errors.Add($"{change.RelativePath}: {braceErr}");
                }
            }
        }

        // 2. Project Manifest & Orphan Source File Completeness Check!
        // Prevents delivering `src/app/page.tsx` without `package.json` + `tsconfig.json`, or `src/App.cs` without `.csproj`!
        VerifyProjectManifestCompleteness(canonicalRoot, changes, settings.ApplyChangesImmediatelyWithCheckpoint, checkersUsed, errors);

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
                FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "package.json") is null).ToList();

            var pyChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".py", StringComparison.OrdinalIgnoreCase)).ToList();

            // 3a. C# / .NET Build (+ dotnet test if test project exists)
            if (csharpChanges.Count > 0)
            {
                var dotnetDirs = csharpChanges
                    .Select(c => FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "*.sln", "*.csproj"))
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
                            var buildOutcome = await RunApprovedVerificationCommandAsync(
                                projDir, "dotnet build --nologo -v q", 60, sessionId, deferredNotes, ct);
                            if (buildOutcome is null) continue;

                            checkersUsed.Add("dotnet-build");
                            if (buildOutcome.ExitCode != 0)
                            {
                                errors.Add($"dotnet build ({FormatRelDir(canonicalRoot, projDir)}) failed:\n{FirstLines(buildOutcome.StdOut + "\n" + buildOutcome.StdErr, 30)}");
                                continue;
                            }

                            bool hasTests = Directory.EnumerateFiles(projDir, "*Test*.csproj", SearchOption.AllDirectories).Any();
                            if (hasTests)
                            {
                                var testOutcome = await RunApprovedVerificationCommandAsync(
                                    projDir, "dotnet test --no-build --nologo -v q", 60, sessionId, deferredNotes, ct);
                                if (testOutcome is not null)
                                {
                                    checkersUsed.Add("dotnet-test");
                                    if (testOutcome.ExitCode != 0)
                                    {
                                        errors.Add($"dotnet test ({FormatRelDir(canonicalRoot, projDir)}) failed:\n{FirstLines(testOutcome.StdOut + "\n" + testOutcome.StdErr, 30)}");
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // 3b. Node / TypeScript / React / Next.js / Vite End-to-End Install + Build + Typecheck
            var pkgJsonChangesOrJs = changes
                .Where(c => FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "package.json") is not null)
                .ToList();

            if (nodeOrTsChanges.Count > 0 || pkgJsonChangesOrJs.Count > 0)
            {
                var nodeProjectDirs = changes
                    .Select(c => FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "package.json")
                                 ?? FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "tsconfig.json"))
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
                            await VerifyNodeProjectBuildAsync(canonicalRoot, nodeDir, sessionId, checkersUsed, deferredNotes, errors, ct);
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

    private void VerifyProjectManifestCompleteness(
        string canonicalRoot,
        IReadOnlyList<PendingDiffChange> changes,
        bool onDisk,
        List<string> checkersUsed,
        List<string> errors)
    {
        // Build virtual view of existing + proposed file paths
        var proposedByRel = changes.ToDictionary(
            c => c.RelativePath.Replace('\\', '/').TrimStart('/'),
            c => c.ProposedContent ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        bool HasFileAnywhere(string fileNameOrPattern)
        {
            if (proposedByRel.Keys.Any(k => MatchesFileNameOrExtension(k, fileNameOrPattern)))
                return true;
            try
            {
                return Directory.EnumerateFiles(canonicalRoot, fileNameOrPattern, SearchOption.AllDirectories)
                    .Any(f => !f.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        // Check A: TypeScript / TSX / JSX project files require package.json (and tsconfig.json for .ts/.tsx)
        var tsOrJsxChanges = changes.Where(c =>
        {
            var p = c.RelativePath;
            return (p.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
                    p.EndsWith(".jsx", StringComparison.OrdinalIgnoreCase) ||
                    (p.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)));
        }).ToList();

        if (tsOrJsxChanges.Count > 0)
        {
            checkersUsed.Add("manifest-check");
            bool hasPackageJson = HasFileAnywhere("package.json");
            bool needsTsConfig = tsOrJsxChanges.Any(c =>
                c.RelativePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase));
            bool hasTsConfig = !needsTsConfig || HasFileAnywhere("tsconfig.json");

            var missingManifests = new List<string>();
            if (!hasPackageJson) missingManifests.Add("package.json");
            if (!hasTsConfig) missingManifests.Add("tsconfig.json");

            if (missingManifests.Count > 0)
            {
                errors.Add(
                    $"PROJECT INCOMPLETE — MISSING MANIFESTS ({string.Join(", ", missingManifests)}): " +
                    $"You created TypeScript/React source files ({string.Join(", ", tsOrJsxChanges.Take(3).Select(c => c.RelativePath))}), " +
                    $"but the workspace has NO {string.Join(" or ", missingManifests)}! The project cannot be installed (`npm install`) or run (`npm run dev` / `npm run build`). " +
                    $"Create complete, valid {string.Join(" and ", missingManifests)} (plus required framework config & global CSS files) right now.");
                return;
            }

            // Check imported npm packages against package.json dependencies!
            string? pkgJsonText = null;
            if (proposedByRel.TryGetValue("package.json", out var propPkg))
            {
                pkgJsonText = propPkg;
            }
            else if (onDisk)
            {
                var nearestPkgDir = FindNearestProjectDirectory(canonicalRoot, tsOrJsxChanges[0].RelativePath, "package.json");
                if (nearestPkgDir is not null)
                {
                    var pkgFile = Path.Combine(nearestPkgDir, "package.json");
                    if (File.Exists(pkgFile)) pkgJsonText = File.ReadAllText(pkgFile);
                }
            }

            if (!string.IsNullOrWhiteSpace(pkgJsonText))
            {
                ValidateImportedPackagesDeclaredInPackageJson(pkgJsonText, changes, errors);
            }
        }

        // Check B: Runnable C# application files (Program.cs / Main / WebApplication / appsettings.json) require a .csproj file
        var csChanges = changes.Where(c => c.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();
        bool hasRunnableCSharpAppMarker = csChanges.Any(c =>
        {
            var fileName = Path.GetFileName(c.RelativePath);
            var body = c.ProposedContent ?? string.Empty;
            return fileName.Equals("Program.cs", StringComparison.OrdinalIgnoreCase) ||
                   fileName.Equals("Startup.cs", StringComparison.OrdinalIgnoreCase) ||
                   body.Contains("static void Main", StringComparison.Ordinal) ||
                   body.Contains("static async Task Main", StringComparison.Ordinal) ||
                   body.Contains("WebApplication.CreateBuilder", StringComparison.Ordinal) ||
                   body.Contains("Host.CreateDefaultBuilder", StringComparison.Ordinal);
        }) || proposedByRel.Keys.Any(k => Path.GetFileName(k).Equals("appsettings.json", StringComparison.OrdinalIgnoreCase));

        if (csChanges.Count > 0 && hasRunnableCSharpAppMarker)
        {
            checkersUsed.Add("manifest-check");
            if (!HasFileAnywhere("*.csproj"))
            {
                errors.Add(
                    $"PROJECT INCOMPLETE — MISSING .csproj: Runnable C# application files ({string.Join(", ", csChanges.Take(3).Select(c => c.RelativePath))}) were created without any `.csproj` project file! Create a valid `.csproj` so `dotnet build` can compile and run the project.");
            }
        }
    }

    private static void ValidateImportedPackagesDeclaredInPackageJson(
        string packageJsonContent,
        IReadOnlyList<PendingDiffChange> changes,
        List<string> errors)
    {
        try
        {
            using var doc = JsonDocument.Parse(packageJsonContent);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var section in new[] { "dependencies", "devDependencies", "peerDependencies" })
            {
                if (doc.RootElement.TryGetProperty(section, out var obj) && obj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in obj.EnumerateObject())
                    {
                        declared.Add(prop.Name);
                    }
                }
            }

            var missingPkgs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ch in changes)
            {
                var ext = Path.GetExtension(ch.RelativePath).ToLowerInvariant();
                if (ext is not (".ts" or ".tsx" or ".js" or ".jsx" or ".mjs")) continue;

                foreach (Match m in JsImportPackageRegex.Matches(ch.ProposedContent ?? string.Empty))
                {
                    var spec = m.Groups[1].Value;
                    if (spec.StartsWith('.') || spec.StartsWith('/') || spec.StartsWith("@/") || spec.StartsWith("~/") || spec.StartsWith("node:"))
                        continue;

                    // Extract npm package root name (`@scope/pkg/sub` -> `@scope/pkg`, `next/navigation` -> `next`)
                    string pkgName;
                    if (spec.StartsWith('@'))
                    {
                        var parts = spec.Split('/');
                        pkgName = parts.Length >= 2 ? $"{parts[0]}/{parts[1]}" : spec;
                    }
                    else
                    {
                        pkgName = spec.Split('/')[0];
                    }

                    if (BuiltInNodeModules.Contains(pkgName)) continue;
                    if (!declared.Contains(pkgName))
                    {
                        missingPkgs.Add(pkgName);
                    }
                }
            }

            if (missingPkgs.Count > 0)
            {
                errors.Add(
                    $"MISSING NPM DEPENDENCIES IN package.json: Your source files import [{string.Join(", ", missingPkgs)}], " +
                    $"but they are NOT declared in `package.json` dependencies/devDependencies! Add them to `package.json` so `npm install` and `npm run build` succeed.");
            }
        }
        catch
        {
            // Malformed JSON is already reported by json-parse check
        }
    }

    private async Task<TerminalCommandResult?> RunApprovedVerificationCommandAsync(
        string workingDir,
        string command,
        int timeoutSeconds,
        string? sessionId,
        List<string> deferredNotes,
        CancellationToken ct)
    {
        var liveSettings = await _settingsService.GetSettingsAsync(ct);
        if (_approvalService.RequiresApproval(command, liveSettings))
        {
            var decision = await _approvalService.RequestApprovalAsync(
                sessionId,
                workingDir,
                command,
                "Otomatik kod doğrulama (kurulum / build / test) için terminal izni bekleniyor.",
                ct);

            if (decision == TerminalApprovalDecision.Reject)
            {
                deferredNotes.Add($"skipped '{command}' (terminal approval not granted)");
                return null;
            }

            if (decision == TerminalApprovalDecision.ApproveAndAllowAlways)
            {
                liveSettings.TerminalApprovalPolicy = "auto_all";
                liveSettings.RequireApprovalForMutatingCommands = false;
                await _settingsService.SaveSettingsAsync(liveSettings, ct);
            }
        }

        return await _terminalService.RunCommandAsync(workingDir, command, timeoutSeconds, ct);
    }

    private async Task VerifyNodeProjectBuildAsync(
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
            var installRes = await RunApprovedVerificationCommandAsync(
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
                    $"npm install ({FormatRelDir(canonicalRoot, nodeDir)}) failed (exit {installRes.ExitCode}):\n" +
                    FirstLines(installRes.StdErr + "\n" + installRes.StdOut, 25));
                return;
            }
        }

        if (hasBuildScript)
        {
            var buildRes = await RunApprovedVerificationCommandAsync(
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
                    $"npm run build ({FormatRelDir(canonicalRoot, nodeDir)}) failed (exit {buildRes.ExitCode}):\n" +
                    FirstLines(buildRes.StdOut + "\n" + buildRes.StdErr, 30));
            }
        }
        else if (File.Exists(tsConfigPath))
        {
            var tscRes = await RunApprovedVerificationCommandAsync(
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
                    $"TypeScript check ({FormatRelDir(canonicalRoot, nodeDir)}) failed:\n" +
                    FirstLines(tscRes.StdOut + "\n" + tscRes.StdErr, 25));
            }
        }
    }

    private static bool MatchesFileNameOrExtension(string relativePath, string pattern)
    {
        var fileName = Path.GetFileName(relativePath);
        if (pattern.StartsWith("*.", StringComparison.Ordinal))
        {
            return fileName.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(fileName, pattern, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatRelDir(string root, string dir)
    {
        var rel = Path.GetRelativePath(root, dir);
        return string.IsNullOrWhiteSpace(rel) ? "." : rel;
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

            var res = await RunApprovedVerificationCommandAsync(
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
                errors.Add($"{checkerName} {change.RelativePath} failed:\n{FirstLines(res.StdErr + "\n" + res.StdOut, 15)}");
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

    private string? FindNearestProjectDirectory(string canonicalRoot, string relativeFilePath, params string[] patterns)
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

    private static void VerifyHtmlStructure(string relPath, string html, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(html) || html.Trim().Length < 20)
        {
            errors.Add($"{relPath}: HTML file is empty or truncated.");
            return;
        }

        int openScripts = Regex.Matches(html, @"<script\b", RegexOptions.IgnoreCase).Count;
        int closeScripts = Regex.Matches(html, @"</script>", RegexOptions.IgnoreCase).Count;
        if (openScripts != closeScripts)
        {
            errors.Add($"{relPath}: Unclosed <script> tag detected ({openScripts} opened vs {closeScripts} closed). File may have been truncated.");
            return;
        }

        foreach (Match m in ScriptBlockRegex.Matches(html))
        {
            var js = m.Groups[1].Value;
            if (!AreBracesBalancedInCode(js, out var reason))
            {
                errors.Add($"{relPath} (<script> block): {reason}");
                break;
            }
        }
    }

    private static bool AreBracesBalancedInCode(string code, out string error)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            error = string.Empty;
            return true;
        }

        int curly = 0, paren = 0, bracket = 0;
        bool inSingle = false, inDouble = false, inTemplate = false, inLineComment = false, inBlockComment = false;

        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            char next = i + 1 < code.Length ? code[i + 1] : '\0';

            if (inLineComment)
            {
                if (c == '\n') inLineComment = false;
                continue;
            }
            if (inBlockComment)
            {
                if (c == '*' && next == '/') { inBlockComment = false; i++; }
                continue;
            }
            if (inSingle)
            {
                if (c == '\\') { i++; continue; }
                if (c == '\'') inSingle = false;
                continue;
            }
            if (inDouble)
            {
                if (c == '\\') { i++; continue; }
                if (c == '"') inDouble = false;
                continue;
            }
            if (inTemplate)
            {
                if (c == '\\') { i++; continue; }
                if (c == '`') inTemplate = false;
                continue;
            }

            if (c == '/' && next == '/') { inLineComment = true; i++; continue; }
            if (c == '/' && next == '*') { inBlockComment = true; i++; continue; }
            if (c == '\'') { inSingle = true; continue; }
            if (c == '"') { inDouble = true; continue; }
            if (c == '`') { inTemplate = true; continue; }

            switch (c)
            {
                case '{': curly++; break;
                case '}': curly--; break;
                case '(': paren++; break;
                case ')': paren--; break;
                case '[': bracket++; break;
                case ']': bracket--; break;
            }
        }

        if (curly != 0)
        {
            error = $"Unbalanced curly braces '{{}}' (delta {curly}).";
            return false;
        }
        if (paren != 0)
        {
            error = $"Unbalanced parentheses '()' (delta {paren}).";
            return false;
        }
        if (bracket != 0)
        {
            error = $"Unbalanced brackets '[]' (delta {bracket}).";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string FirstLines(string text, int maxLines)
    {
        var lines = (text ?? string.Empty)
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Take(maxLines);
        return string.Join("\n", lines);
    }
}
