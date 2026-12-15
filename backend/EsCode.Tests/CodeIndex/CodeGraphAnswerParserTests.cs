using EsCode.Application.Models;
using EsCode.Application.Services.CodeIndex.Ask;

namespace EsCode.Tests.CodeIndex;

/// <summary>Lenient reading of a model's answer: valid JSON, JSON in noise, malformed JSON and plain prose.</summary>
public sealed class CodeGraphAnswerParserTests
{
    private static readonly CodeGraphResult Graph = new(
        "payment",
        true,
        [],
        [
            new CodeGraphLayer("api", "API", [new CodeGraphNode("api:src/controllers/paymentController.ts", "api", "src/controllers/paymentController.ts", "PaymentController", "class", 3, 1, false, "dir")]),
            new CodeGraphLayer("application", "Application", [new CodeGraphNode("api:src/services/paymentService.ts", "api", "src/services/paymentService.ts", "PaymentService", "class", 4, 0, true, "dir")]),
            new CodeGraphLayer("infrastructure", "Infrastructure", [new CodeGraphNode("api:src/repositories/paymentRepository.ts", "api", "src/repositories/paymentRepository.ts", "PaymentRepository", "class", 3, 1, false, "dir")])
        ],
        [],
        new CodeGraphTruncation(false, false, false),
        2,
        60);

    private static readonly CodeGraphAskContext Context = new(
        "ctx",
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["N1"] = "api:src/services/paymentService.ts",
            ["N2"] = "api:src/controllers/paymentController.ts",
            ["N3"] = "api:src/repositories/paymentRepository.ts"
        },
        ["api:src/services/paymentService.ts", "api:src/controllers/paymentController.ts", "api:src/repositories/paymentRepository.ts"],
        2,
        [],
        [],
        false);

    private static CodeGraphAnswer Parse(string raw) => CodeGraphAnswerParser.Parse(raw, Graph, Context);

    [Fact]
    public void ValidJson_IsReadWithHandlesResolved()
    {
        var answer = Parse("""
            {
              "summary": "PaymentService ödemeyi alır ve kaydeder.",
              "whatItDoes": ["Tutarı doğrular", "Depoya kaydeder"],
              "connections": [
                {"relation": "caller", "node": "N2", "file": "src/controllers/paymentController.ts", "line": 8, "note": "post() çağırır"},
                {"relation": "dependency", "node": "N3", "line": 9}
              ],
              "flow": ["N2", "N1", "N3"],
              "nodes": ["N1", "N2", "N3", "N99"]
            }
            """);

        Assert.True(answer.Structured);
        Assert.Equal("PaymentService ödemeyi alır ve kaydeder.", answer.Summary);
        Assert.Equal(["Tutarı doğrular", "Depoya kaydeder"], answer.WhatItDoes);
        var caller = answer.Connections[0];
        Assert.Equal("caller", caller.Relation);
        Assert.Equal("api:src/controllers/paymentController.ts", caller.NodeId);
        Assert.Equal(8, caller.Line);
        Assert.Equal("PaymentController", caller.Label);
        Assert.Equal("src/repositories/paymentRepository.ts", answer.Connections[1].Path);
        Assert.Equal(["api:src/controllers/paymentController.ts", "api:src/services/paymentService.ts", "api:src/repositories/paymentRepository.ts"], answer.Flow);
        // N99 is not in the graph: never highlighted.
        Assert.Equal(3, answer.NodeIds.Count);
    }

    [Fact]
    public void JsonInsideFenceAfterReasoning_WithTrailingCommasAndOtherKeys_IsRead()
    {
        var answer = Parse("""
            <think>The user asks in Turkish… {not json}</think>
            İşte yanıt:
            ```json
            {
              "özet": "Ödeme servisi.",
              "what_it_does": "- Ödemeyi alır\n- Kaydeder",
              "connected_to": ["PaymentController", "src/repositories/paymentRepository.ts:3",],
              "call_chain": "PaymentController -> PaymentService -> PaymentRepository",
            }
            ```
            """);

        Assert.True(answer.Structured);
        Assert.Equal("Ödeme servisi.", answer.Summary);
        Assert.Equal(["Ödemeyi alır", "Kaydeder"], answer.WhatItDoes);
        Assert.Equal(2, answer.Connections.Count);
        Assert.Equal(3, answer.Flow.Count);
        Assert.DoesNotContain("<think>", answer.RawText);
    }

    [Fact]
    public void MalformedJson_FallsBackToText_AndKeepsMentionedFiles()
    {
        var raw = "{ \"summary\": \"PaymentService ödemeyi işler, src/controllers/paymentController.ts:8 tarafından çağrılır\", \"whatItDoes\": [\"x\" ";

        var answer = Parse(raw);

        Assert.False(answer.Structured);
        Assert.Contains("PaymentService ödemeyi işler", answer.Summary);
        var link = Assert.Single(answer.Connections);
        Assert.Equal("api:src/controllers/paymentController.ts", link.NodeId);
        Assert.Equal(8, link.Line);
        Assert.Contains("api:src/controllers/paymentController.ts", answer.NodeIds);
    }

    [Fact]
    public void PlainText_BecomesTheSummary_WithHandlesAndPathsLinked()
    {
        var answer = Parse("Bu servis (N1) N2 tarafından çağrılır ve paymentRepository.ts dosyasına yazar. Başka bir şey bilmiyorum.");

        Assert.False(answer.Structured);
        Assert.StartsWith("Bu servis", answer.Summary);
        Assert.Equal(["api:src/services/paymentService.ts", "api:src/controllers/paymentController.ts", "api:src/repositories/paymentRepository.ts"], answer.NodeIds);
        Assert.Empty(answer.WhatItDoes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<think>only reasoning, never finished")]
    [InlineData("{}")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"summary\": 42, \"connections\": \"N1\"}")]
    [InlineData("{{{{{{{{{{{{{{{{{{{{")]
    public void OddAnswers_NeverThrow(string raw)
    {
        var answer = Parse(raw);

        Assert.NotNull(answer.Summary);
        Assert.NotEmpty(answer.Summary);
    }

    [Fact]
    public void UnknownFiles_InConnections_AreKeptForOpening_ButNotHighlighted()
    {
        var answer = Parse("""{"summary":"s","connections":[{"relation":"consumer","file":"src/other/elsewhere.ts","line":5}]}""");

        var link = Assert.Single(answer.Connections);
        Assert.Null(link.NodeId);
        Assert.Equal("src/other/elsewhere.ts", link.Path);
        Assert.Equal(5, link.Line);
        Assert.Empty(answer.NodeIds);
    }

    [Fact]
    public void MarkdownWithAQuotedJsonExample_IsReadAsTheWholeMarkdown()
    {
        var raw = "## PaymentService\n" + string.Concat(Enumerable.Repeat("PaymentService ödemeyi yönetir ve N2 tarafından çağrılır. ", 8)) +
                  "\nÖrnek kayıt: {\"summary\": \"örnek\"}\n\n- N3: veri katmanı\n";

        var answer = CodeGraphAnswerParser.Parse(raw, Graph, Context, truncated: true);

        Assert.False(answer.Structured);
        Assert.True(answer.Truncated);
        Assert.StartsWith("## PaymentService", answer.Summary);
        Assert.Contains("- `src/repositories/paymentRepository.ts`: veri katmanı", answer.Summary);
        Assert.Contains("`src/controllers/paymentController.ts` tarafından", answer.Summary);
        Assert.Contains("api:src/repositories/paymentRepository.ts", answer.NodeIds);
    }
}
