using EsCode.Benchmarks.Reporting;

namespace EsCode.Tests.Benchmarks;

/// <summary>Machine paths must not reach a report in any spelling: long or short Windows names, escaped or not.</summary>
public sealed class ReportSanitizerPathTests
{
    [Theory]
    [InlineData(@"C:\Users\runneradmin\AppData\Local\Temp\escode-bench-c942a7c4\workspace\calc.py")]
    [InlineData(@"C:\Users\RUNNER~1\AppData\Local\Temp\escode-bench-c942a7c4\workspace\calc.py")]
    [InlineData(@"C:\\Users\\runneradmin\\AppData\\Local\\Temp\\escode-bench-c942a7c4\\workspace\\calc.py")]
    [InlineData(@"C:\\\\Users\\\\runneradmin\\\\AppData\\\\Local\\\\Temp\\\\escode-bench-c942a7c4\\\\workspace")]
    [InlineData("/private/var/folders/l6/abc/T/escode-bench-c942a7c4/workspace/calc.py")]
    [InlineData("/home/someone/tmp/escode-bench-c942a7c4/workspace/calc.py")]
    public void ARunDirectoryPath_InAnySpelling_IsReplaced(string path)
    {
        var sanitizer = new ReportSanitizer();

        var text = sanitizer.Sanitize($"Traceback: File \"{path}\", line 9");

        Assert.DoesNotContain("escode-bench-", text, StringComparison.Ordinal);
        Assert.DoesNotContain("runneradmin", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RUNNER~1", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("someone", text, StringComparison.Ordinal);
        Assert.Contains(ReportSanitizer.RunDirectoryLabel, text, StringComparison.Ordinal);
        Assert.StartsWith("Traceback: File \"", text, StringComparison.Ordinal);
        Assert.EndsWith("\", line 9", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TextWithoutARunDirectory_IsUnchanged()
    {
        const string text = "verification failed (exit code 1): expected 3, got 4 at src/calc.py:12";

        Assert.Equal(text, new ReportSanitizer().Sanitize(text));
    }
}
