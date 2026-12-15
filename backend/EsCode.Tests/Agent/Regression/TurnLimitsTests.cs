using EsCode.Application.Services.Agent;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Agent.Regression;

public sealed class TurnLimitsTests
{
    [Fact]
    public void DefaultSettings_GiveTheDocumentedDefaults()
    {
        var limits = TurnLimits.FromSettings(new AppSettings());

        Assert.Equal(TurnLimits.Default, limits);
        Assert.Equal(120, limits.MaxModelRounds);
        Assert.Equal(300, limits.MaxToolCalls);
        Assert.Equal(3, limits.MaxRepeatedToolCalls);
        Assert.Equal(5, limits.MaxNoProgressRounds);
        Assert.Equal(8, limits.MaxDeniedToolCalls);
    }

    [Fact]
    public void SettingsFromAnOlderVersion_DeserialiseToTheDefaults()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"MaxToolIterations\":17}")!;

        Assert.Equal(17, settings.MaxToolIterations);
        Assert.Equal(TurnLimits.Default, TurnLimits.FromSettings(settings));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(42, 42)]
    [InlineData(100000, 500)]
    public void ModelRounds_AreClamped(int configured, int expected) =>
        Assert.Equal(expected, TurnLimits.FromSettings(new AppSettings { MaxModelRoundsPerTurn = configured }).MaxModelRounds);

    [Fact]
    public void ZeroOrNegativeValues_CanNotSwitchTheProtectionOff()
    {
        var limits = TurnLimits.FromSettings(new AppSettings
        {
            MaxToolCallsPerTurn = 0,
            MaxRepeatedToolCalls = 0,
            MaxNoProgressRounds = -1,
            MaxDeniedToolCalls = 0
        });

        Assert.Equal(new TurnLimits(120, 1, 2, 2, 1), limits);
    }

    [Fact]
    public void HugeValues_AreCapped()
    {
        var limits = TurnLimits.FromSettings(new AppSettings
        {
            MaxModelRoundsPerTurn = int.MaxValue,
            MaxToolCallsPerTurn = int.MaxValue,
            MaxRepeatedToolCalls = int.MaxValue,
            MaxNoProgressRounds = int.MaxValue,
            MaxDeniedToolCalls = int.MaxValue
        });

        Assert.Equal(new TurnLimits(500, 5000, 20, 50, 100), limits);
    }
}
