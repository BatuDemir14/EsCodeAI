using EsCode.Application.Models;
using EsCode.Application.Services.Commands;

namespace EsCode.Tests.Commands;

public sealed class SlashCommandParsingTests
{
    private static SlashCommand Parse(string text)
    {
        Assert.True(SlashCommandFileParser.TryParse("fix-tests", text, SlashCommand.WorkspaceSource, out var command, out var error), error);
        return command!;
    }

    private static string ParseError(string text)
    {
        Assert.False(SlashCommandFileParser.TryParse("fix-tests", text, SlashCommand.WorkspaceSource, out var command, out var error));
        Assert.Null(command);
        return error!;
    }

    [Fact]
    public void WithFrontMatter_ReadsDescriptionModeModel_AndTheBody()
    {
        var command = Parse("---\ndescription: \"Fix failing tests\"\nmode: debug\nmodel: gpt-4.1\n---\nFix the tests in $ARGUMENTS.\n");

        Assert.Equal("fix-tests", command.Name);
        Assert.Equal("Fix failing tests", command.Description);
        Assert.Equal("debug", command.ModeId);
        Assert.Equal("gpt-4.1", command.ModelId);
        Assert.Equal("Fix the tests in $ARGUMENTS.", command.Template);
        Assert.True(command.AcceptsArguments);
    }

    [Fact]
    public void WithoutFrontMatter_TheWholeFileIsTheBody_AndTheFirstLineDescribesIt()
    {
        var command = Parse("# Run and fix the tests\r\nRun the test suite and fix what fails.\r\n");

        Assert.Equal("Run and fix the tests", command.Description);
        Assert.Null(command.ModeId);
        Assert.Null(command.ModelId);
        Assert.StartsWith("# Run and fix the tests\nRun the test suite", command.Template);
        Assert.False(command.AcceptsArguments);
    }

    [Fact]
    public void UnknownFrontMatterKeys_AreIgnored_NeverHonoured()
    {
        var command = Parse("---\nallowed-tools: run_terminal\napproval: auto\n# comment\n\n---\nBody");

        Assert.Equal("Body", command.Template);
        Assert.Null(command.ModeId);
    }

    [Fact]
    public void UnclosedFrontMatter_IsRejected()
    {
        Assert.Contains("kapanmamış", ParseError("---\ndescription: x\nBody without a closing line"));
    }

    [Fact]
    public void AFrontMatterLineThatIsNotKeyValue_IsRejected()
    {
        Assert.Contains("2. satır", ParseError("---\nthis is not yaml\n---\nBody"));
    }

    [Theory]
    [InlineData("---\nmode: agent; rm -rf /\n---\nBody")]
    [InlineData("---\nmodel: a b\n---\nBody")]
    public void InvalidModeOrModelValues_AreRejected(string text)
    {
        Assert.Contains("geçersiz", ParseError(text));
    }

    [Fact]
    public void AnEmptyBody_IsRejected()
    {
        Assert.Contains("boş", ParseError("---\ndescription: x\n---\n   \n"));
    }

    [Fact]
    public void ALongDescription_IsCapped()
    {
        var command = Parse($"---\ndescription: {new string('d', 500)}\n---\nBody");

        Assert.True(command.Description.Length <= SlashCommandFileParser.MaxDescriptionLength + 1);
    }

    [Fact]
    public void Arguments_ReplaceEveryPlaceholder()
    {
        Assert.Equal("Fix api now, then api again.", SlashCommandText.Expand("Fix $ARGUMENTS now, then $ARGUMENTS again.", "  api  "));
    }

    [Fact]
    public void EmptyArguments_LeaveNoPlaceholderBehind()
    {
        Assert.Equal("Fix the tests:", SlashCommandText.Expand("Fix the tests: $ARGUMENTS", ""));
    }

    [Fact]
    public void ArgumentsWithoutAPlaceholder_AreAppended()
    {
        Assert.Equal("Run the tests.\n\nonly unit", SlashCommandText.Expand("Run the tests.", "only unit"));
        Assert.Equal("Run the tests.", SlashCommandText.Expand("Run the tests.", " "));
    }

    [Theory]
    [InlineData("/fix-tests api and db", "fix-tests", "api and db")]
    [InlineData("  /Fix-Tests\nmultiline\nargs", "fix-tests", "multiline\nargs")]
    [InlineData("/review", "review", "")]
    [InlineData("/workspace:deploy now", "workspace:deploy", "now")]
    public void Invocations_AreSplitIntoNameAndArguments(string prompt, string name, string args)
    {
        Assert.True(SlashCommandText.TryParseInvocation(prompt, out var parsedName, out var parsedArgs));
        Assert.Equal(name, parsedName);
        Assert.Equal(args, parsedArgs);
    }

    [Theory]
    [InlineData("please /fix-tests")]
    [InlineData("/")]
    [InlineData("/-bad")]
    [InlineData("/path/to/file")]
    [InlineData("")]
    public void TextThatDoesNotStartWithACommandName_IsNoInvocation(string prompt)
    {
        Assert.False(SlashCommandText.TryParseInvocation(prompt, out _, out _));
    }

    [Theory]
    [InlineData("fix-tests.md", "fix-tests")]
    [InlineData("Deploy_Docs.md", "deploy_docs")]
    [InlineData("has space.md", null)]
    [InlineData("-dash.md", null)]
    [InlineData("ünicode.md", null)]
    public void FileNames_BecomeValidatedCommandNames(string fileName, string? expected)
    {
        Assert.Equal(expected, SlashCommandText.NameFromFileName(fileName));
    }
}
