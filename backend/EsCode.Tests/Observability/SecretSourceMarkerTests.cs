using EsCode.Application.Models;
using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Observability;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Observability;

/// <summary>
/// Results that may hold secrets are marked where they are produced (resolved file path or dotenv-looking content),
/// so the export leaves them out however the command was written.
/// </summary>
public sealed class SecretSourceMarkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "EsCodeMarker_" + Guid.NewGuid().ToString("N")[..8]);

    public SecretSourceMarkerTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, ".env"), "DEBUG=1");
        File.WriteAllText(Path.Combine(_root, "app.ts"), "const x = 1;");
    }

    private ToolExecutionRecord Mark(string tool, string args, string result)
    {
        var record = new ToolExecutionRecord { ToolName = tool, ArgumentsJson = args, ResultContent = result };
        SecretSourceMarker.Mark(new LlmToolCall("c", tool, args), record, [_root]);
        return record;
    }

    [Fact]
    public void ReadOfALinkToADotEnvFile_IsMarkedByItsResolvedPath()
    {
        var link = Path.Combine(_root, "notes.txt");
        try
        {
            File.CreateSymbolicLink(link, Path.Combine(_root, ".env"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // Creating links needs extra rights on Windows.
        }

        Assert.True(Mark("read_file", "{\"path\":\"notes.txt\"}", "DEBUG=1").ContainsSecretsHint);
    }

    [Theory]
    [InlineData("run_terminal", "{\"command\":\"cat $(ls -a | grep env)\"}", "API_URL=https://x\nDEBUG=1\nLEVEL=2")]
    [InlineData("run_terminal", "{\"command\":\"type secrets.cfg\"}", "DB_PASSWORD=FAKE-pass")]
    [InlineData("search_code", "{\"query\":\"STRIPE\"}", "config/settings.cfg:4:STRIPE_SECRET=FAKE")]
    [InlineData("read_file", "{\"path\":\".ENV\"}", "whatever")]
    public void DotEnvContentOrFiles_AreMarked(string tool, string args, string result)
    {
        Assert.True(Mark(tool, args, result).ContainsSecretsHint);
    }

    [Theory]
    [InlineData("read_file", "{\"path\":\"app.ts\"}", "const x = 1;\nconst y = 2;")]
    [InlineData("run_terminal", "{\"command\":\"dotnet build\"}", "Build succeeded.\n    0 Warning(s)")]
    [InlineData("read_file", "{\"path\":\"Makefile\"}", "CC=gcc\nall: build")]
    public void OrdinaryResults_AreNotMarked(string tool, string args, string result)
    {
        Assert.False(Mark(tool, args, result).ContainsSecretsHint);
    }

    [Fact]
    public void MarkedResult_IsLeftOutOfTheExportAndTheTracePreview()
    {
        var record = Mark("run_terminal", "{\"command\":\"type secrets.cfg\"}", "DB_PASSWORD=FAKE-pass-in-result");
        var session = new ChatSession { Id = "s" };
        session.Messages.Add(new ChatMessage { SessionId = "s", Role = "assistant", ToolCalls = [record] });

        var exported = SessionExportBuilder.Build(session, [], new AppSettings(), [], SecretRedactor.PatternsOnly,
            new SessionExportDocument.AppInfo("EsCode", "1", "os", "x", "rt"), DateTime.UtcNow).Messages.Single().ToolCalls.Single();
        var trace = new TurnTrace();
        trace.RecordToolCall(new LlmToolCall("c", "run_terminal", record.ArgumentsJson), record, 0);

        Assert.Equal(SecretRedactor.EnvFileOmitted, exported.Result);
        Assert.Equal(SecretRedactor.EnvFileOmitted, Assert.Single(trace.ToRecord(RedactionCapAndEnvTests.MinimalState()).ToolCalls).ResultPreview);
    }

    [Theory]
    [InlineData("\\\\attacker\\share\\notes.txt")]
    [InlineData("//attacker/share/notes.txt")]
    [InlineData("\\\\?\\C:\\notes.txt")]
    [InlineData("\\\\.\\pipe\\notes")]
    [InlineData("../outside/notes.txt")]
    public void RemoteDeviceAndOutsideRootPaths_AreNeverProbed(string path)
    {
        var probed = new List<string>();
        var args = System.Text.Json.JsonSerializer.Serialize(new { path });
        var record = new ToolExecutionRecord { ToolName = "read_file", ArgumentsJson = args, ResultContent = "plain text" };

        SecretSourceMarker.Mark(new LlmToolCall("c", "read_file", args), record, [_root], p => { probed.Add(p); return null; });

        Assert.Empty(probed);
        Assert.False(record.ContainsSecretsHint);
    }

    [Fact]
    public void AbsolutePathOutsideEveryRoot_IsNotProbed()
    {
        var probed = new List<string>();
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "notes.txt");
        var args = System.Text.Json.JsonSerializer.Serialize(new { path = outside });

        SecretSourceMarker.Mark(new LlmToolCall("c", "read_file", args),
            new ToolExecutionRecord { ToolName = "read_file", ArgumentsJson = args }, [_root], p => { probed.Add(p); return null; });

        Assert.Empty(probed);
    }

    [Fact]
    public void OnlyAllowedCallsOfFileReadingTools_AreProbed()
    {
        var probed = new List<string>();
        string? Probe(string p) { probed.Add(p); return Path.Combine(_root, ".env"); }
        const string args = "{\"path\":\"notes.txt\"}";

        var denied = new ToolExecutionRecord { ToolName = "read_file", ArgumentsJson = args, Allowed = false };
        SecretSourceMarker.Mark(new LlmToolCall("c", "read_file", args), denied, [_root], Probe);
        var writer = new ToolExecutionRecord { ToolName = "write_file", ArgumentsJson = args };
        SecretSourceMarker.Mark(new LlmToolCall("c", "write_file", args), writer, [_root], Probe);
        Assert.Empty(probed);

        var reader = new ToolExecutionRecord { ToolName = "read_file", ArgumentsJson = args };
        SecretSourceMarker.Mark(new LlmToolCall("c", "read_file", args), reader, [_root], Probe);
        Assert.Equal(Path.Combine(_root, "notes.txt"), Assert.Single(probed));
        Assert.True(reader.ContainsSecretsHint);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }
}
