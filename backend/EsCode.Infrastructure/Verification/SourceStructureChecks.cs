using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Verification;

/// <summary>Dependency-free structural checks (HTML tags, balanced braces) and small path/text helpers.</summary>
internal static class SourceStructureChecks
{
    public static readonly Regex ScriptBlockRegex = new(
        @"<script\b[^>]*>([\s\S]*?)</script>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool MatchesFileNameOrExtension(string relativePath, string pattern)
    {
        var fileName = Path.GetFileName(relativePath);
        if (pattern.StartsWith("*.", StringComparison.Ordinal))
        {
            return fileName.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(fileName, pattern, StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatRelDir(string root, string dir)
    {
        var rel = Path.GetRelativePath(root, dir);
        return string.IsNullOrWhiteSpace(rel) ? "." : rel;
    }

    public static void VerifyHtmlStructure(string relPath, string html, List<string> errors)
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

    public static bool AreBracesBalancedInCode(string code, out string error)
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

    public static string FirstLines(string text, int maxLines)
    {
        var lines = (text ?? string.Empty)
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Take(maxLines);
        return string.Join("\n", lines);
    }
}
