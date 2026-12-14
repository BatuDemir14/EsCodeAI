using EsCode.Application.Services.Agent.Compaction;

namespace EsCode.Tests.Agent;

public sealed class CompactionTriggerTests
{
    [Theory]
    [InlineData(7999, 10000, 80, false)]
    [InlineData(8000, 10000, 80, false)]
    [InlineData(8001, 10000, 80, true)]
    [InlineData(5001, 10000, 50, true)]
    [InlineData(9000, 10000, 95, false)]
    public void IsOverThreshold_ComparesAgainstTheConfiguredShareOfTheInputBudget(int used, int budget, int percent, bool expected) =>
        Assert.Equal(expected, CompactionTrigger.IsOverThreshold(used, budget, percent));

    [Fact]
    public void IsOverThreshold_ClampsNonsensePercentages_AndIgnoresAMissingBudget()
    {
        Assert.False(CompactionTrigger.IsOverThreshold(500, 10000, 0)); // 0 % would summarise on every turn
        Assert.True(CompactionTrigger.IsOverThreshold(1001, 10000, 0)); // clamped to 10 %
        Assert.False(CompactionTrigger.IsOverThreshold(10000, 10000, 500)); // clamped to 100 %
        Assert.False(CompactionTrigger.IsOverThreshold(5000, 0, 80));
    }

    [Theory]
    [InlineData(2000, 256)]
    [InlineData(8000, 1000)]
    [InlineData(200000, 1500)]
    public void SummaryMaxTokens_IsAnEighthOfTheBudget_WithinBounds(int budget, int expected) =>
        Assert.Equal(expected, CompactionTrigger.SummaryMaxTokens(budget));

    [Fact]
    public void IsWorthCompacting_NeedsEnoughMessagesAndClearlyMoreTextThanTheSummaryAdds()
    {
        Assert.False(CompactionTrigger.IsWorthCompacting(3, 50000, 8000));
        Assert.False(CompactionTrigger.IsWorthCompacting(10, 1999, 8000));
        Assert.True(CompactionTrigger.IsWorthCompacting(4, 2000, 8000));
    }
}
