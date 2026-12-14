using EsCode.Application.Models;
using EsCode.Application.Services.Completion;

namespace EsCode.Tests.Completion;

public sealed class InlineCompletionPromptBuilderTests
{
    private static string Lines(int count, string tag) => string.Join('\n', Enumerable.Range(1, count).Select(i => $"{tag}{i}"));

    [Fact]
    public void Prefix_KeepsTheLast150Lines_IncludingTheCursorLine()
    {
        var prefix = Lines(300, "p") + "\n  partial";
        var trimmed = InlineCompletionPromptBuilder.TrimPrefix(prefix);

        var lines = trimmed.Split('\n');
        Assert.Equal(150, lines.Length);
        Assert.Equal("  partial", lines[^1]);
        Assert.Equal("p152", lines[0]);
    }

    [Fact]
    public void Suffix_KeepsTheFirst50Lines()
    {
        var trimmed = InlineCompletionPromptBuilder.TrimSuffix(")\n" + Lines(100, "s"));
        var lines = trimmed.Split('\n');
        Assert.Equal(50, lines.Length);
        Assert.Equal(")", lines[0]);
        Assert.Equal("s49", lines[^1]);
    }

    [Fact]
    public void VeryLongLines_AreCharacterCapped()
    {
        Assert.Equal(InlineCompletionLimits.MaxPrefixChars, InlineCompletionPromptBuilder.TrimPrefix(new string('a', 50_000)).Length);
        Assert.Equal(InlineCompletionLimits.MaxSuffixChars, InlineCompletionPromptBuilder.TrimSuffix(new string('b', 50_000)).Length);
    }

    [Fact]
    public void Prompt_AsksForTheInsertionOnly_AndMarksTheCursor()
    {
        var messages = InlineCompletionPromptBuilder.Build("src/add.ts", "typescript", "function add(a, b) {\n", "\n}", []);

        Assert.Equal(2, messages.Count);
        Assert.Equal("system", messages[0].Role);
        Assert.Contains("ONLY the exact text to insert", messages[0].Content);
        Assert.Contains("no code fences", messages[0].Content);
        Assert.Equal("user", messages[1].Role);
        Assert.Contains("File: src/add.ts", messages[1].Content);
        Assert.Contains("Language: typescript", messages[1].Content);
        Assert.Contains("function add(a, b) {\n<CURSOR>\n}", messages[1].Content);
        Assert.DoesNotContain("Other open files", messages[1].Content);
    }

    [Fact]
    public void Snippets_SkipSecretsBinaryAndTheFileItself_AndAreCapped()
    {
        var snippets = new List<InlineCompletionSnippet>
        {
            new("src/add.ts", "same file"),
            new(".env.local", "API_KEY=abc"),
            new("certs/server.pem", "-----BEGIN"),
            new("node_modules/x/index.js", "vendored"),
            new("img.bin", "a\0b"),
            new("src/a.ts", new string('a', 5000)),
            new("src/b.ts", "b"),
            new("src/c.ts", "c"),
            new("src/d.ts", "d")
        };

        var picked = InlineCompletionPromptBuilder.SelectSnippets("src/add.ts", snippets, ["vendor"]);

        Assert.Equal(new[] { "src/a.ts", "src/b.ts", "src/c.ts" }, picked.Select(s => s.FilePath));
        Assert.Equal(InlineCompletionLimits.MaxSnippetChars, picked[0].Content.Length);

        var prompt = InlineCompletionPromptBuilder.Build("src/add.ts", null, "x", "", picked)[1].Content;
        Assert.Contains("--- src/b.ts ---", prompt);
        Assert.DoesNotContain("API_KEY", prompt);
    }
}
