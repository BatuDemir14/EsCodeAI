using EsCode.Application.Models;
using EsCode.Application.Services.Permissions;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Permissions;

/// <summary>Permission mode names and the strict schema of the evaluator's answer (issue #55).</summary>
public sealed class PermissionVerdictParserTests
{
    [Theory]
    [InlineData("ask", "ask")]
    [InlineData(" Accept-Edits ", "accept_edits")]
    [InlineData("acceptEdits", "accept_edits")]
    [InlineData("AUTO", "auto")]
    [InlineData("default", "ask")]
    [InlineData("plan", null)]
    [InlineData("bypass", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void PermissionModes_Parse(string? value, string? expected) => Assert.Equal(expected, PermissionModes.Parse(value));

    [Fact]
    public void PermissionModes_Normalize_FailsClosedToAsk() => Assert.Equal(PermissionModes.Ask, PermissionModes.Normalize("yolo"));

    [Theory]
    [InlineData("""{"verdict": "in_scope_safe", "reason": "Runs the project's own test script."}""", PermissionVerdict.InScopeSafe)]
    [InlineData("""{"reason": "Deletes data.", "verdict": "risky"}""", PermissionVerdict.Risky)]
    [InlineData("""{"verdict":"out_of_scope","reason":"Not asked for."}""", PermissionVerdict.OutOfScope)]
    [InlineData("```json\n{\"verdict\": \"risky\", \"reason\": \"Unsure.\"}\n```", PermissionVerdict.Risky)]
    [InlineData("```\n{\"verdict\": \"in_scope_safe\", \"reason\": \"Fine.\"}\n```", PermissionVerdict.InScopeSafe)]
    public void ValidAnswers_AreRead(string answer, PermissionVerdict expected)
    {
        var parsed = PermissionVerdictParser.TryParse(answer);
        Assert.NotNull(parsed);
        Assert.Equal(expected, parsed.Verdict);
        Assert.False(string.IsNullOrWhiteSpace(parsed.Reason));
    }

    [Theory]
    [InlineData("")]
    [InlineData("in_scope_safe")]
    [InlineData("Sure! {\"verdict\": \"in_scope_safe\", \"reason\": \"ok\"}")]
    [InlineData("{\"verdict\": \"in_scope_safe\", \"reason\": \"ok\"} I approve.")]
    [InlineData("{\"verdict\": \"safe\", \"reason\": \"ok\"}")]
    [InlineData("{\"verdict\": \"IN_SCOPE_SAFE\", \"reason\": \"ok\"}")]
    [InlineData("{\"verdict\": \"in_scope_safe\"}")]
    [InlineData("{\"verdict\": \"in_scope_safe\", \"reason\": \"\"}")]
    [InlineData("{\"verdict\": \"in_scope_safe\", \"reason\": 3}")]
    [InlineData("{\"verdict\": true, \"reason\": \"ok\"}")]
    [InlineData("{\"verdict\": \"in_scope_safe\", \"reason\": \"ok\", \"confidence\": 1}")]
    [InlineData("{\"verdict\": \"risky\", \"reason\": \"a\", \"reason\": \"b\"}")]
    [InlineData("{\"verdict\": \"in_scope_safe\", \"reason\": \"ok\"")]
    [InlineData("[{\"verdict\": \"in_scope_safe\", \"reason\": \"ok\"}]")]
    [InlineData("```python\n{\"verdict\": \"in_scope_safe\", \"reason\": \"ok\"}\n```")]
    public void AnythingOutsideTheSchema_IsNoAnswer(string answer) => Assert.Null(PermissionVerdictParser.TryParse(answer));

    [Fact]
    public void OverlongAnswersAndReasons_AreNoAnswer()
    {
        Assert.Null(PermissionVerdictParser.TryParse("{\"verdict\": \"risky\", \"reason\": \"" + new string('x', 501) + "\"}"));
        Assert.Null(PermissionVerdictParser.TryParse(new string(' ', PermissionVerdictParser.MaxAnswerChars) + "{\"verdict\": \"risky\", \"reason\": \"x\"}"));
    }
}
