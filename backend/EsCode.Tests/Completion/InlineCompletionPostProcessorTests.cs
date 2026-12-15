using EsCode.Application.Services.Completion;

namespace EsCode.Tests.Completion;

/// <summary>Cleaning of raw model answers before they become ghost text.</summary>
public sealed class InlineCompletionPostProcessorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    [InlineData("```ts\n```")]
    [InlineData("```")]
    public void EmptyAnswers_BecomeEmpty(string? raw)
        => Assert.Equal(string.Empty, InlineCompletionPostProcessor.Clean(raw, "const a = ", ";"));

    [Fact]
    public void CodeFence_IsRemoved_AndProseAroundItIsDropped()
    {
        var raw = "Here is the completion:\n```typescript\n  return a + b;\n```\nThis adds the two numbers.";
        Assert.Equal("  return a + b;", InlineCompletionPostProcessor.Clean(raw, "function add(a, b) {\n", "\n"));
    }

    [Fact]
    public void UnclosedFence_KeepsTheBody()
        => Assert.Equal("x + 1", InlineCompletionPostProcessor.Clean("```js\nx + 1", "const y = ", ""));

    [Fact]
    public void ExplanationLines_WithoutFence_AreDropped()
    {
        var raw = "Sure! Here's the code:\n  return a * b;\n\nThis code multiplies the numbers.";
        Assert.Equal("  return a * b;", InlineCompletionPostProcessor.Clean(raw, "function mul(a, b) {\n", "\n}"));
    }

    [Fact]
    public void TailRepeatingTheCodeAfterTheCursor_IsCut()
    {
        var prefix = "function add(a: number, b: number) {\n";
        var suffix = "\n}\n\nexport default add;";
        var raw = "  return a + b;\n}";

        Assert.Equal("  return a + b;", InlineCompletionPostProcessor.Clean(raw, prefix, suffix));
    }

    [Fact]
    public void MultiLineTailRepeatingTheSuffix_IsCut()
    {
        var raw = "  const c = a + b;\n  return c;\n}\nexport default add;";
        Assert.Equal("  const c = a + b;\n  return c;",
            InlineCompletionPostProcessor.Clean(raw, "function add(a, b) {\n", "\n}\nexport default add;\n"));
    }

    [Fact]
    public void ClosingParenthesisAlreadyAfterTheCursor_IsNotRepeated()
        => Assert.Equal("a, b", InlineCompletionPostProcessor.Clean("a, b)", "console.log(", ");"));

    [Fact]
    public void SingleLetterOverlap_IsNotTreatedAsRepetition()
        => Assert.Equal(" && b", InlineCompletionPostProcessor.Clean(" && b", "if (a", "b) {"));

    [Fact]
    public void AnswerThatOnlyRepeatsTheSuffix_BecomesEmpty()
        => Assert.Equal(string.Empty, InlineCompletionPostProcessor.Clean("}", "  return 1;\n", "\n}"));

    [Fact]
    public void EchoOfTheCursorLine_IsStripped()
    {
        Assert.Equal("sole.log(x);", InlineCompletionPostProcessor.Clean("console.log(x);", "  con", "\n"));
        Assert.Equal(" x * 2;", InlineCompletionPostProcessor.Clean("  return x * 2;", "def f(x):\n  return", ""));
    }

    [Fact]
    public void EchoOfSeveralPrefixLines_IsStripped()
    {
        var prefix = "int Sum(int a, int b)\n{\n";
        Assert.Equal("    return a + b;", InlineCompletionPostProcessor.Clean("int Sum(int a, int b)\n{\n    return a + b;", prefix, "\n}"));
    }

    [Fact]
    public void CursorMarker_IsNeverInserted()
        => Assert.Equal("value", InlineCompletionPostProcessor.Clean("<CURSOR>value", "x = ", ""));

    [Fact]
    public void LongAnswers_AreCappedAtALineEnd()
    {
        var raw = string.Join('\n', Enumerable.Range(0, 200).Select(i => $"line{i} = {i};"));
        var cleaned = InlineCompletionPostProcessor.Clean(raw, "", "");

        Assert.Equal(InlineCompletionLimits.MaxCompletionLines, cleaned.Split('\n').Length);
        Assert.True(cleaned.Length <= InlineCompletionLimits.MaxCompletionChars);

        var wide = string.Join('\n', Enumerable.Range(0, 40).Select(_ => new string('a', 100)));
        var capped = InlineCompletionPostProcessor.Clean(wide, "", "");
        Assert.True(capped.Length <= InlineCompletionLimits.MaxCompletionChars);
        Assert.All(capped.Split('\n'), l => Assert.Equal(100, l.Length));
    }

    [Fact]
    public void WindowsLineEndings_AreNormalised()
        => Assert.Equal("  return 1;", InlineCompletionPostProcessor.Clean("  return 1;\r\n}\r\n", "f() {\r\n", "\r\n}"));
}
