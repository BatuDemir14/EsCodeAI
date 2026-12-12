using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Verification;

public sealed class WorkspaceCodeVerifier : ICodeVerificationService
{
    private readonly ITerminalService _terminalService;
    private readonly IWorkspaceService _workspaceService;

    private static readonly Regex ScriptBlockRegex = new(
        @"<script\b[^>]*>([\s\S]*?)</script>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public WorkspaceCodeVerifier(ITerminalService terminalService, IWorkspaceService workspaceService)
    {
        _terminalService = terminalService;
        _workspaceService = workspaceService;
    }

    public async Task<VerificationResult> VerifyChangesAsync(
        string workspaceRoot,
        IReadOnlyList<PendingDiffChange> changes,
        AppSettings settings,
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

        // 1. Always validate ProposedContent directly in-process first (never stale disk!)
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

        // 2. Multi-Language Compiler / CLI Syntax Checks (independent `if` blocks so mixed-language turns check ALL languages!)
        if (settings.AllowAgentTerminal)
        {
            var csharpChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();

            var tsChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)).ToList();

            var jsChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase) ||
                c.RelativePath.EndsWith(".cjs", StringComparison.OrdinalIgnoreCase)).ToList();

            var pyChanges = changes.Where(c =>
                c.RelativePath.EndsWith(".py", StringComparison.OrdinalIgnoreCase)).ToList();

            // 2a. C# / .NET Build (discovers nearest .csproj / .sln walking up from changed files to workspaceRoot)
            if (csharpChanges.Count > 0)
            {
                var dotnetDirs = csharpChanges
                    .Select(c => FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "*.csproj", "*.sln"))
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
                            checkersUsed.Add("dotnet-build");
                            var res = await _terminalService.RunCommandAsync(projDir, "dotnet build --nologo -v q", timeoutSeconds: 40, ct);
                            if (res.ExitCode != 0)
                            {
                                errors.Add($"dotnet build ({Path.GetRelativePath(canonicalRoot, projDir)}) failed:\n{FirstLines(res.StdOut + "\n" + res.StdErr, 25)}");
                            }
                        }
                    }
                }
            }

            // 2b. TypeScript Check (discovers nearest tsconfig.json walking up from changed files to workspaceRoot)
            if (tsChanges.Count > 0)
            {
                var tsDirs = tsChanges
                    .Select(c => FindNearestProjectDirectory(canonicalRoot, c.RelativePath, "tsconfig.json"))
                    .Where(d => d is not null)
                    .Select(d => d!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (tsDirs.Count > 0)
                {
                    if (!settings.ApplyChangesImmediatelyWithCheckpoint)
                    {
                        deferredNotes.Add("tsc deferred (changes staged off-disk awaiting Accept)");
                    }
                    else
                    {
                        foreach (var tsDir in tsDirs)
                        {
                            checkersUsed.Add("tsc-noEmit");
                            var res = await _terminalService.RunCommandAsync(tsDir, "npx tsc --noEmit", timeoutSeconds: 35, ct);
                            if (res.ExitCode != 0)
                            {
                                errors.Add($"TypeScript check ({Path.GetRelativePath(canonicalRoot, tsDir)}) failed:\n{FirstLines(res.StdOut + "\n" + res.StdErr, 25)}");
                            }
                        }
                    }
                }
            }

            // 2c. JavaScript Syntax Check (validates ProposedContent via temp scratch file when staged off-disk!)
            if (jsChanges.Count > 0)
            {
                checkersUsed.Add("node-check");
                foreach (var jc in jsChanges.Take(4))
                {
                    await VerifySingleFileWithTempSupportAsync(
                        canonicalRoot,
                        jc,
                        settings.ApplyChangesImmediatelyWithCheckpoint,
                        targetPath => $"node --check \"{targetPath}\"",
                        "node --check",
                        errors,
                        ct);
                }
            }

            // 2d. Python Syntax Check (validates ProposedContent via temp scratch file when staged off-disk!)
            if (pyChanges.Count > 0)
            {
                checkersUsed.Add("py-compile");
                foreach (var pc in pyChanges.Take(4))
                {
                    await VerifySingleFileWithTempSupportAsync(
                        canonicalRoot,
                        pc,
                        settings.ApplyChangesImmediatelyWithCheckpoint,
                        targetPath => $"python -m py_compile \"{targetPath}\"",
                        "python syntax check",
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
        string label,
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

            var res = await _terminalService.RunCommandAsync(canonicalRoot, buildCommand(targetArg), timeoutSeconds: 15, ct);
            if (res.ExitCode != 0)
            {
                errors.Add($"{label} {change.RelativePath} failed:\n{FirstLines(res.StdErr + "\n" + res.StdOut, 15)}");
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
        var currentDir = Path.GetDirectoryName(fullFile);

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
