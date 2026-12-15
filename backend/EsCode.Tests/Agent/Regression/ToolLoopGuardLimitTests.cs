using EsCode.Application.Services;
using EsCode.Application.Services.Agent;

namespace EsCode.Tests.Agent.Regression;

/// <summary>The loop guard on its own: which pattern trips which rule, with which reason, at which count.</summary>
public sealed class ToolLoopGuardLimitTests
{
    private static (string, string, bool, bool, string?, string?, string?) Ok(string tool, string args) =>
        (tool, args, true, true, null, null, "ok");

    private static (string, string, bool, bool, string?, string?, string?) Fail(string tool, string args, string output) =>
        (tool, args, true, false, null, null, output);

    private static (string, string, bool, bool, string?, string?, string?) Denied(string tool, string args) =>
        (tool, args, false, false, null, null, "ToolBroker Permission Denied");

    private static (string, string, bool, bool, string?, string?, string?) Write(string path, string sha) =>
        ("write_file", $"{{\"path\":\"{path}\",\"sha\":\"{sha}\"}}", true, true, path, sha, "written");

    private static void Round(ToolLoopGuard guard, params (string, string, bool, bool, string?, string?, string?)[] calls) =>
        guard.RecordIterationCalls(calls);

    [Fact]
    public void ThirdIdenticalCall_IsARepeatedToolCall()
    {
        var guard = new ToolLoopGuard();
        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));
        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));
        Assert.False(guard.IsStuck);

        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));

        Assert.True(guard.IsStuck);
        Assert.Equal(TurnStopReasons.RepeatedToolCall, guard.StuckKind);
        Assert.Contains("Sonsuz döngü koruması", guard.StuckReason);
    }

    [Fact]
    public void KeyOrderAndWhitespace_DoNotHideARepeat()
    {
        var guard = new ToolLoopGuard();
        Round(guard, Ok("read_file", "{\"path\":\"a\",\"startLine\":1}"));
        Round(guard, Ok("read_file", "{\"startLine\":1,\"path\":\"a\"}"));
        Round(guard, Ok("READ_FILE", "{ \"path\": \"a\", \"startLine\": 1 }"));

        Assert.Equal(TurnStopReasons.RepeatedToolCall, guard.StuckKind);
    }

    [Fact]
    public void AlternatingCalls_TripOnTheThirdOccurrenceOfTheFirst()
    {
        var guard = new ToolLoopGuard();
        for (int i = 0; i < 4; i++)
        {
            Round(guard, Ok("read_file", $"{{\"path\":\"{(i % 2 == 0 ? "a" : "b")}\"}}"));
            Assert.False(guard.IsStuck);
        }

        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));

        Assert.Equal(TurnStopReasons.RepeatedToolCall, guard.StuckKind);
    }

    [Fact]
    public void AFileChangeBetweenRepeats_MakesTheRepeatLegitimate()
    {
        var guard = new ToolLoopGuard();
        for (int i = 0; i < 6; i++)
        {
            Round(guard, Write("src/a.cs", "sha" + i));
            Round(guard, Fail("run_terminal", "{\"command\":\"npm test\"}", "error " + i));
        }

        Assert.False(guard.IsStuck);
    }

    [Fact]
    public void RepeatLimit_FollowsTheConfiguredValue()
    {
        var guard = new ToolLoopGuard(TurnLimits.Default with { MaxRepeatedToolCalls = 5 });
        for (int i = 0; i < 4; i++)
        {
            Round(guard, Ok("read_file", "{\"path\":\"a\"}"));
        }
        Assert.False(guard.IsStuck);

        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));

        Assert.Equal(TurnStopReasons.RepeatedToolCall, guard.StuckKind);
    }

    [Fact]
    public void RoundsWithoutAnythingNew_AreNoProgress_AtTheConfiguredCount()
    {
        var guard = new ToolLoopGuard(TurnLimits.Default with { MaxRepeatedToolCalls = 20, MaxNoProgressRounds = 3 });
        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));
        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));
        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));
        Assert.False(guard.IsStuck);

        Round(guard, Ok("read_file", "{\"path\":\"a\"}"));

        Assert.Equal(TurnStopReasons.NoProgress, guard.StuckKind);
        Assert.Contains("Son 3 araç turunda", guard.StuckReason);
        Assert.False(guard.HasRecentForwardProgress);
    }

    [Fact]
    public void FourFailuresInARow_AreToolFailures()
    {
        var guard = new ToolLoopGuard();
        for (int i = 0; i < 3; i++)
        {
            Round(guard, Fail("read_file", $"{{\"path\":\"missing{i}\"}}", "not found " + i));
        }
        Assert.False(guard.IsStuck);

        Round(guard, Fail("read_file", "{\"path\":\"missing3\"}", "not found 3"));

        Assert.Equal(TurnStopReasons.ToolFailures, guard.StuckKind);
    }

    [Fact]
    public void DeniedCallsAddUpOverTheTurn_EvenWhenEveryRoundAlsoHasASuccess()
    {
        var guard = new ToolLoopGuard();
        for (int i = 0; i < 7; i++)
        {
            Round(guard, Denied("write_file", $"{{\"path\":\"plans/p.md\",\"content\":\"v{i}\"}}"), Ok("read_file", $"{{\"path\":\"f{i}\"}}"));
            Assert.False(guard.IsStuck);
        }

        Round(guard, Denied("write_file", "{\"path\":\"plans/p.md\",\"content\":\"v7\"}"), Ok("read_file", "{\"path\":\"f7\"}"));

        Assert.Equal(TurnStopReasons.DeniedTools, guard.StuckKind);
        Assert.Contains("reddedildi", guard.StuckReason);
    }

    [Fact]
    public void DeniedLimit_FollowsTheConfiguredValue()
    {
        var guard = new ToolLoopGuard(TurnLimits.Default with { MaxDeniedToolCalls = 2 });
        Round(guard, Denied("write_file", "{\"path\":\"a\"}"), Ok("read_file", "{\"path\":\"a\"}"));
        Assert.False(guard.IsStuck);

        Round(guard, Ok("read_file", "{\"path\":\"b\"}"), Denied("write_file", "{\"path\":\"b\"}"));

        Assert.Equal(TurnStopReasons.DeniedTools, guard.StuckKind);
    }

    [Fact]
    public void SameFailingCommandWithTheSameOutputAcrossEdits_IsARepeatedFailure()
    {
        var guard = new ToolLoopGuard();
        for (int i = 0; i < 2; i++)
        {
            Round(guard, Fail("run_terminal", "{\"command\":\"npm run build\"}", "TS2304: Cannot find name 'x' (12ms)"));
            Round(guard, Write("src/a.ts", "sha" + i));
        }
        Assert.False(guard.IsStuck);

        Round(guard, Fail("run_terminal", "{\"command\":\"npm run build\"}", "TS2304: Cannot find name 'x' (98ms)"));

        Assert.Equal(TurnStopReasons.RepeatedFailure, guard.StuckKind);
    }

    [Fact]
    public void WritingAFileBackAndForth_IsFileOscillation()
    {
        var guard = new ToolLoopGuard();
        Round(guard, Write("src/a.ts", "A"));
        Round(guard, Write("src/a.ts", "B"));
        Round(guard, Write("src/a.ts", "A"));
        Assert.False(guard.IsStuck);

        Round(guard, Write("src/a.ts", "B"));

        Assert.Equal(TurnStopReasons.FileOscillation, guard.StuckKind);
    }

    [Fact]
    public void ProductiveTurn_IsNeverStuck_AndKeepsReportingProgress()
    {
        var guard = new ToolLoopGuard();
        for (int i = 0; i < 100; i++)
        {
            Round(guard, Write($"src/m{i}.ts", "sha" + i), Ok("read_file", $"{{\"path\":\"src/m{i}.ts\"}}"));
        }

        Assert.False(guard.IsStuck);
        Assert.Null(guard.StuckKind);
        Assert.True(guard.HasRecentForwardProgress);
    }
}
