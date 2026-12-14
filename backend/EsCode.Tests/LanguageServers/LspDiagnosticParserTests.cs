using System.Text.Json;
using EsCode.Application.Models;
using EsCode.Infrastructure.LanguageServers;

namespace EsCode.Tests.LanguageServers;

/// <summary>publishDiagnostics payloads in the shapes real servers send.</summary>
public sealed class LspDiagnosticParserTests
{
    // Captured from typescript-language-server 4.x (numeric code, source "typescript", 0-based positions).
    private const string TypeScriptSample = """
        {"uri":"file:///tmp/ws/src/a.ts","diagnostics":[
          {"range":{"start":{"line":0,"character":6},"end":{"line":0,"character":7}},"message":"Type 'string' is not assignable to type 'number'.","severity":1,"code":2322,"source":"typescript","tags":[]},
          {"range":{"start":{"line":2,"character":0},"end":{"line":2,"character":3}},"message":"'foo' is declared but its value is never read.","severity":4,"code":6133,"source":"typescript","tags":[1]}
        ]}
        """;

    // Shape of csharp-ls (string code, multi-line message).
    private const string CSharpSample = """
        {"uri":"file:///C:/proj/Program.cs","version":3,"diagnostics":[
          {"range":{"start":{"line":4,"character":8},"end":{"line":4,"character":11}},"severity":1,"code":"CS0103","source":"csharp","message":"The name 'Foo' does not exist\nin the current context"}
        ]}
        """;

    [Fact]
    public void TypeScriptPayload_IsConvertedTo1BasedEntries()
    {
        var (uri, diagnostics) = LspDiagnosticParser.Parse(JsonElement.Parse(TypeScriptSample));

        Assert.Equal("file:///tmp/ws/src/a.ts", uri);
        Assert.Equal(2, diagnostics.Count);
        Assert.Equal(new DiagnosticEntry(1, 7, 1, 8, "error", "Type 'string' is not assignable to type 'number'.", "typescript", "2322"), diagnostics[0]);
        Assert.Equal("hint", diagnostics[1].Severity);
    }

    [Fact]
    public void CSharpPayload_KeepsStringCode_AndMessage()
    {
        var (_, diagnostics) = LspDiagnosticParser.Parse(JsonElement.Parse(CSharpSample));

        var only = Assert.Single(diagnostics);
        Assert.Equal(("CS0103", 5, 9, "error"), (only.Code, only.Line, only.Column, only.Severity));
        Assert.Contains("\n", only.Message);
    }

    [Fact]
    public void MissingSeverityRangeOrMessage_IsTolerated()
    {
        var (_, diagnostics) = LspDiagnosticParser.Parse(JsonElement.Parse("""
            {"uri":"file:///a.ts","diagnostics":[{"message":"no range"},{"range":{"start":{"line":3}},"message":"partial"},{"severity":2},42]}
            """));

        Assert.Equal(2, diagnostics.Count);
        Assert.Equal((1, 1, "error"), (diagnostics[0].Line, diagnostics[0].Column, diagnostics[0].Severity));
        Assert.Equal(4, diagnostics[1].Line);
    }

    [Fact]
    public void HugePayloads_AreCapped()
    {
        var items = string.Join(",", Enumerable.Range(0, 800).Select(i =>
            $"{{\"range\":{{\"start\":{{\"line\":{i},\"character\":0}},\"end\":{{\"line\":{i},\"character\":1}}}},\"message\":\"{new string('m', 3000)}\"}}"));
        var (_, diagnostics) = LspDiagnosticParser.Parse(JsonElement.Parse($"{{\"uri\":\"file:///a.ts\",\"diagnostics\":[{items}]}}"));

        Assert.Equal(LspDiagnosticParser.MaxDiagnosticsPerFile, diagnostics.Count);
        Assert.All(diagnostics, d => Assert.Equal(LspDiagnosticParser.MaxStoredMessageChars, d.Message.Length));
    }
}
