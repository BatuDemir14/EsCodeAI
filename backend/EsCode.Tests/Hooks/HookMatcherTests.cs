using EsCode.Application.Services.Hooks;

namespace EsCode.Tests.Hooks;

/// <summary>The matcher is an anchored, case-insensitive regex over the tool name (issue #16, "matcher eşleşmesi").</summary>
public sealed class HookMatcherTests
{
    [Theory]
    [InlineData(null, "write_file", true)]
    [InlineData("", "anything", true)]
    [InlineData("*", "run_terminal", true)]
    [InlineData("write_file|edit_file|batch_write_files", "write_file", true)]
    [InlineData("write_file|edit_file|batch_write_files", "edit_file", true)]
    [InlineData("write_file|edit_file|batch_write_files", "batch_write_files", true)]
    [InlineData("write_file|edit_file|batch_write_files", "read_file", false)]
    [InlineData("write_file", "batch_write_files", false)]
    [InlineData("write_file", "write_file_extra", false)]
    [InlineData("WRITE_FILE", "write_file", true)]
    [InlineData(".*_file", "read_file", true)]
    [InlineData("code_.*", "code_graph", true)]
    [InlineData("code_.*", "run_terminal", false)]
    public void Matches(string? matcher, string toolName, bool expected) =>
        Assert.Equal(expected, HookMatcher.Matches(matcher, toolName));

    [Fact]
    public void AToolMatcher_NeverMatchesAMissingToolName() =>
        Assert.False(HookMatcher.Matches("write_file", null));

    [Fact]
    public void ACatastrophicPattern_TimesOut_AndMatchesNothing() =>
        Assert.False(HookMatcher.Matches("(a+)+b", new string('a', 5000) + "c"));

    [Theory]
    [InlineData("(")]
    [InlineData("[a-")]
    public void AnInvalidPattern_IsReported(string matcher) =>
        Assert.NotNull(HookMatcher.Validate(matcher));
}
