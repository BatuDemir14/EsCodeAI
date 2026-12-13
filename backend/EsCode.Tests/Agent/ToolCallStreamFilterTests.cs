using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Agent;

public sealed class ToolCallStreamFilterTests
{
    private const string Call = "<tool_call>{\"name\": \"read_file\", \"arguments\": {\"path\": \"a.txt\"}}</tool_call>";

    private static string Run(params string[] chunks)
    {
        var filter = new ToolCallStreamFilter();
        var visible = string.Concat(chunks.Select(filter.Append));
        return visible + filter.Flush();
    }

    [Fact]
    public void TagInASingleChunk_IsRemoved()
        => Assert.Equal("Before  after", Run("Before " + Call + " after"));

    [Fact]
    public void TagSplitAcrossTwoChunks_IsRemoved()
        => Assert.Equal("Before  after", Run("Before <tool_", "call>{\"name\": \"read_file\"}</tool_call> after"));

    [Fact]
    public void TagSplitAcrossThreeChunks_IsRemoved()
        => Assert.Equal("Before  after", Run("Before <to", "ol_call>{\"name\": \"read_file\"}</tool", "_call> after"));

    [Fact]
    public void TwoConsecutiveTags_AreBothRemoved()
        => Assert.Equal("AB", Run("A" + Call + Call + "B"));

    [Fact]
    public void UnterminatedTag_HidesEverythingAfterIt()
        => Assert.Equal("Before ", Run("Before <tool_call>{\"name\": \"read_", "file\", \"arguments\": {}}"));

    [Fact]
    public void EveryPossibleSplitPoint_GivesTheSameResult()
    {
        const string text = "Hello " + Call + " middle " + Call + " end <b>bold</b>";
        for (var split = 0; split <= text.Length; split++)
        {
            Assert.Equal("Hello  middle  end <b>bold</b>", Run(text[..split], text[split..]));
        }

        Assert.Equal("Hello  middle  end <b>bold</b>", Run(text.Select(c => c.ToString()).ToArray()));
    }

    [Fact]
    public void PartialTagThatNeverCompletes_IsReleasedAsText()
    {
        var filter = new ToolCallStreamFilter();
        Assert.Equal("a ", filter.Append("a <tool"));
        Assert.Equal("<tool", filter.Flush());
        Assert.Equal("x <tools> y", Run("x <tool", "s> y"));
    }

    [Fact]
    public void TagMatching_IsCaseInsensitive_LikeTheParser()
        => Assert.Equal("ab", Run("a<TOOL_CALL>{}</Tool_Call>b"));

    [Fact]
    public void Strip_CleansAFinishedText()
        => Assert.Equal("Done.", ToolCallStreamFilter.Strip(Call + "Done."));
}
