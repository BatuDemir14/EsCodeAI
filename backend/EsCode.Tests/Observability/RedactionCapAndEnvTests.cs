using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Agent;
using EsCode.Application.Services.Observability;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Observability;

/// <summary>
/// Security review of the export (issue #59): text is redacted before it is capped, a cap never ends in half a
/// secret, and dotenv content in tool results never leaves the app.
/// </summary>
public sealed class RedactionCapAndEnvTests
{
    private const string PatternKey = "sk-ant-api03-FAKE-SplitAtTheCapBoundary-FAKE0000000";
    private const string OpaqueKey = "FAKE-OpaqueCredentialWithoutAnyKnownPrefix-FAKE00000";

    private static void AssertNoPrefix(string secret, string text)
    {
        for (int length = 12; length <= secret.Length; length++)
        {
            Assert.False(text.Contains(secret[..length], StringComparison.Ordinal), $"'{secret[..length]}' leaked");
        }
    }

    private static string Straddling(string secret, int cap) => new string('a', cap - 20) + " " + secret + " tail";

    private static SessionExportDocument Export(ToolExecutionRecord tool, SecretRedactor redactor)
    {
        var session = new ChatSession { Id = "s", Title = "t" };
        session.Messages.Add(new ChatMessage { SessionId = "s", Role = "assistant", Content = "ok", ToolCalls = [tool] });
        return SessionExportBuilder.Build(session, [], new AppSettings(), [], redactor,
            new SessionExportDocument.AppInfo("EsCode", "1", "os", "arm64", "rt"), DateTime.UtcNow);
    }

    [Theory]
    [InlineData(PatternKey)]
    [InlineData(OpaqueKey)]
    public void ExportedToolText_CutAtTheCap_LeaksNoPartOfAKey(string secret)
    {
        var redactor = new SecretRedactor([OpaqueKey], null, null);
        var text = Straddling(secret, SessionExportBuilder.MaxToolChars);

        var tool = Export(new ToolExecutionRecord { ToolName = "run_terminal", ArgumentsJson = text, ResultContent = text }, redactor)
            .Messages.Single().ToolCalls.Single();

        AssertNoPrefix(secret, tool.Arguments);
        AssertNoPrefix(secret, tool.Result);
    }

    [Fact]
    public void TracePreview_StoredWhileTheTurnRuns_EndsBeforeAnUnknownSecret()
    {
        var trace = new TurnTrace();
        var text = Straddling(OpaqueKey, TraceText.PreviewChars);

        trace.RecordToolCall(new LlmToolCall("c", "run_terminal", text), new ToolExecutionRecord { ToolName = "run_terminal", ResultContent = text }, 0);
        trace.RecordToolCall(new LlmToolCall("d", "run_terminal", Straddling(PatternKey, TraceText.PreviewChars)), new ToolExecutionRecord { ToolName = "run_terminal" }, 0);

        var stored = trace.ToRecord(MinimalState()).ToolCalls;
        AssertNoPrefix(OpaqueKey, stored[0].ArgumentsPreview);
        AssertNoPrefix(OpaqueKey, stored[0].ResultPreview);
        AssertNoPrefix(PatternKey, stored[1].ArgumentsPreview);
    }

    [Fact]
    public void Cap_MovesBackToTheStartOfAWord()
    {
        Assert.StartsWith("hello …", TraceText.Cap("hello abcdefghij", 9), StringComparison.Ordinal);
        Assert.Equal("short", TraceText.Cap("short", 9));
    }

    [Theory]
    [InlineData("config/.env.local:3:DB_PASS=grep-secret-1\nconfig/.env.local:4:API_URL=x")]
    [InlineData("$ cat .env.local\nAPI_URL=https://x\nSECRET_THING=cat-secret-2")]
    [InlineData("Found 2 matches in ./prod.env\nTOKEN_A=find-secret-3")]
    [InlineData("C:\\app\\.env:1:KEY=win-secret-4")]
    public void ToolResult_NamingADotEnvFile_IsOmittedWhole(string result)
    {
        var redacted = SecretRedactor.PatternsOnly.RedactToolText(result, 2000);

        Assert.Equal(SecretRedactor.EnvFileOmitted, redacted);
    }

    [Theory]
    [InlineData("const port = process.env.PORT;")]
    [InlineData("import.meta.env.VITE_URL is read at build time")]
    [InlineData("see docs/environment.md")]
    public void CodeThatOnlyMentionsEnvironmentVariables_IsKept(string result)
    {
        Assert.Equal(result, SecretRedactor.PatternsOnly.RedactToolText(result, 2000));
    }

    [Theory]
    [InlineData("Server=db;Database=app;User Id=sa;Password=Tr0ub4dor-77;", "Tr0ub4dor-77")]
    [InlineData("ConnectionStrings__Default=Host=db;Username=app;Password=pw-123456", "Host=db;Username=app")]
    [InlineData("dsn postgres://app:pw-9876abc@db:5432/x", "pw-9876abc")]
    [InlineData("OPENAI_KEY=plainvalue123", "plainvalue123")]
    [InlineData("GITHUB_TOKEN=tokval-998877", "tokval-998877")]
    [InlineData("AWS_SECRET=awsval-445566", "awsval-445566")]
    [InlineData("PASSWORD=pwval-112233", "pwval-112233")]
    [InlineData("mysql -u root --pwd=cli-pass-77", "cli-pass-77")]
    public void SecretAssignments_InATerminalResult_AreRedacted(string result, string secret)
    {
        var redacted = SecretRedactor.PatternsOnly.RedactToolText("ExitCode: 0\nSTDOUT:\n" + result, 2000);

        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void ExportedReadOfAFile_ThatPointsAtADotEnv_DropsTheResult()
    {
        var tool = Export(new ToolExecutionRecord
        {
            ToolName = "search_code",
            ArgumentsJson = "{\"query\":\"DB_PASS\"}",
            ResultContent = "backend/.env.production:7:DB_PASS=search-secret-5"
        }, SecretRedactor.PatternsOnly).Messages.Single().ToolCalls.Single();

        Assert.Equal(SecretRedactor.EnvFileOmitted, tool.Result);
    }

    internal static AgentTurnState MinimalState() => new()
    {
        Request = new ChatTurnRequest("s", "p", "agent", null, null, null),
        Settings = new AppSettings(),
        UserPromptText = "p",
        Workspace = string.Empty,
        Mode = new ModeProfile(),
        Provider = new LlmProviderConfig(),
        ApiKey = string.Empty,
        ModelId = "m",
        AvailableInputBudget = 1000,
        MaxOutputTokens = 100,
        Session = new ChatSession()
    };
}
