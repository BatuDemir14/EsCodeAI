using System.Diagnostics;
using EsCode.Infrastructure.CodeIndex.Extraction;
using Xunit.Abstractions;

namespace EsCode.Tests.CodeIndex;

/// <summary>
/// Expected symbols and edges for a small sample of each supported language. These run the real tree-sitter
/// grammars, so they also prove the native libraries load on the platform the tests run on.
/// </summary>
[Collection(TimingSensitiveCollection.Name)]
public sealed class SymbolExtractorTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

    private static string[] Symbols(FileExtraction x) =>
        x.Symbols.Select(s => $"{s.Kind} {(s.Container is null ? "" : s.Container + ".")}{s.Name} {s.StartLine}-{s.EndLine}").ToArray();

    private static string[] Edges(FileExtraction x, string kind) =>
        x.Edges.Where(e => e.Kind == kind).Select(e => $"{e.Source ?? "<file>"} -> {e.Target} @{e.Line}").ToArray();

    [Fact]
    public void CSharp_SymbolsAndEdges()
    {
        const string source = """
            using System.Text;
            using EsCode.Application.Interfaces;

            namespace Sample;

            public interface IGreeter : IDisposable
            {
                string Greet(string name);
            }

            public sealed class Greeter : GreeterBase, IGreeter
            {
                private readonly IToolBroker _broker;

                public Greeter(IToolBroker broker)
                {
                    _broker = broker;
                }

                public string Name { get; set; } = "x";

                public string Greet(string name)
                {
                    var sb = new StringBuilder();
                    Helper.Format<Options>(name);
                    return Describe(name);
                }

                private static string Describe(string value) => value;
            }

            public enum Mood { Happy }
            """;

        var result = new CSharpSymbolExtractor().Extract("src/Greeter.cs", source);

        Assert.Equal("csharp", result.Language);
        Assert.Equal(
            [
                "interface IGreeter 6-9",
                "method IGreeter.Greet 8-8",
                "class Greeter 11-30",
                "constructor Greeter.Greeter 15-18",
                "property Greeter.Name 20-20",
                "method Greeter.Greet 22-27",
                "method Greeter.Describe 29-29",
                "enum Mood 32-32"
            ],
            Symbols(result));
        Assert.Equal("public sealed class Greeter : GreeterBase, IGreeter", result.Symbols.Single(s => s.Name == "Greeter" && s.Kind == "class").Signature);
        Assert.Equal("public string Greet(string name)", result.Symbols.Single(s => s.Name == "Greet" && s.Container == "Greeter").Signature);

        Assert.Equal(["<file> -> System.Text @1", "<file> -> EsCode.Application.Interfaces @2"], Edges(result, CodeEdgeKinds.Imports));
        Assert.Equal(["IGreeter -> IDisposable @6", "Greeter -> GreeterBase @11"], Edges(result, CodeEdgeKinds.Inherits));
        Assert.Equal(["Greeter -> IGreeter @11"], Edges(result, CodeEdgeKinds.Implements));
        Assert.Equal(["Greeter.Greet -> Format @25", "Greeter.Greet -> Describe @26"], Edges(result, CodeEdgeKinds.Calls));
        Assert.Equal(
            ["Greeter -> IToolBroker @13", "Greeter.Greeter -> IToolBroker @15", "Greeter.Greet -> StringBuilder @24", "Greeter.Greet -> Options @25"],
            Edges(result, CodeEdgeKinds.References));
        Assert.Contains("<file> -> Greeter @11", Edges(result, CodeEdgeKinds.Defines));
        Assert.Contains("Greeter -> Greet @22", Edges(result, CodeEdgeKinds.Defines));
    }

    [Fact]
    public void TypeScript_SymbolsAndEdges()
    {
        const string source = """
            import { http } from './services/http';
            import type { Shape } from '../shapes';
            import React from 'react';

            export interface Named extends Shape {
              name: string;
              describe(): string;
            }

            export type Id = string;

            export class Circle extends Base implements Named, Comparable<Circle> {
              name = 'circle';
              area(radius: number): number {
                return compute(radius);
              }
              load = async (id: Id) => {
                await http.get(id);
              };
            }

            export const makeCircle = (r: number): Circle => new Circle();

            export function useThing(): Named {
              return makeCircle(1);
            }

            export const LIMIT = 50;
            """;

        var result = TypeScriptSymbolExtractor.TypeScript().Extract("src/model/circle.ts", source);

        Assert.Equal("typescript", result.Language);
        Assert.Equal(
            [
                "interface Named 5-8",
                "method Named.describe 7-7",
                "type Id 10-10",
                "class Circle 12-20",
                "method Circle.area 14-16",
                "method Circle.load 17-19",
                "function makeCircle 22-22",
                "function useThing 24-26",
                "variable LIMIT 28-28"
            ],
            Symbols(result));
        Assert.Equal("class Circle extends Base implements Named, Comparable<Circle>", result.Symbols.Single(s => s.Name == "Circle").Signature);
        Assert.Equal("area(radius: number): number", result.Symbols.Single(s => s.Name == "area").Signature);

        var imports = result.Edges.Where(e => e.Kind == CodeEdgeKinds.Imports).Select(e => $"{e.Target} => {e.TargetPath ?? "-"}").ToArray();
        Assert.Equal(["./services/http => src/model/services/http", "../shapes => src/shapes", "react => -"], imports);
        Assert.Equal(["Named -> Shape @5", "Circle -> Base @12"], Edges(result, CodeEdgeKinds.Inherits));
        Assert.Equal(["Circle -> Named @12", "Circle -> Comparable @12"], Edges(result, CodeEdgeKinds.Implements));
        Assert.Equal(
            ["Circle.area -> compute @15", "Circle.load -> get @18", "makeCircle -> Circle @22", "useThing -> makeCircle @25"],
            Edges(result, CodeEdgeKinds.Calls));
        var references = Edges(result, CodeEdgeKinds.References);
        Assert.Contains("Circle.load -> Id @17", references);
        Assert.Contains("makeCircle -> Circle @22", references);
        Assert.Contains("useThing -> Named @24", references);
        Assert.DoesNotContain(references, r => r.Contains("-> Id @10", StringComparison.Ordinal));
    }

    [Fact]
    public void Tsx_ComponentsAndJsxUsage()
    {
        const string source = """
            import { Button } from './Button';

            export function Panel({ title }: PanelProps) {
              const onClick = () => save(title);
              return (
                <Card title={title}>
                  <Button onClick={onClick} />
                </Card>
              );
            }
            """;

        var result = TypeScriptSymbolExtractor.TypeScript().Extract("src/ui/Panel.tsx", source);

        Assert.Equal(["function Panel 3-10", "function Panel.onClick 4-4"], Symbols(result));
        Assert.Equal(["Panel.onClick -> save @4"], Edges(result, CodeEdgeKinds.Calls));
        Assert.Equal(
            ["Panel -> PanelProps @3", "Panel -> Card @6", "Panel -> Button @7"],
            Edges(result, CodeEdgeKinds.References));
        Assert.Equal("src/ui/Button", result.Edges.Single(e => e.Kind == CodeEdgeKinds.Imports).TargetPath);
    }

    [Fact]
    public void JavaScript_SymbolsAndEdges()
    {
        const string source = """
            const path = require('path');
            const util = require('./lib/util.js');
            import { run } from './runner.mjs';

            class Job extends Task {
              start() {
                return util.prepare(this);
              }
            }

            function main() {
              const job = new Job();
              run(job.start());
            }

            const helpers = {
              tidy: () => path.normalize('.'),
            };

            module.exports = { main };
            """;

        var result = TypeScriptSymbolExtractor.JavaScript().Extract("tools/job.js", source);

        Assert.Equal("javascript", result.Language);
        Assert.Equal(
            [
                "variable path 1-1",
                "variable util 2-2",
                "class Job 5-9",
                "method Job.start 6-8",
                "function main 11-14",
                "variable helpers 16-18",
                "function helpers.tidy 17-17"
            ],
            Symbols(result));
        var imports = result.Edges.Where(e => e.Kind == CodeEdgeKinds.Imports).Select(e => $"{e.Target} => {e.TargetPath ?? "-"}").ToArray();
        Assert.Equal(["path => -", "./lib/util.js => tools/lib/util", "./runner.mjs => tools/runner"], imports);
        Assert.Equal(["Job -> Task @5"], Edges(result, CodeEdgeKinds.Inherits));
        Assert.Equal(
            ["Job.start -> prepare @7", "main -> Job @12", "main -> run @13", "main -> start @13", "helpers.tidy -> normalize @17"],
            Edges(result, CodeEdgeKinds.Calls));
    }

    [Fact]
    public void Python_SymbolsAndEdges()
    {
        const string source = """
            import os
            import app.core.config as cfg
            from .models import User
            from app.services import mailer


            class Account(User, metaclass=Meta):
                def __init__(self, owner: Owner) -> None:
                    self.owner = owner

                def notify(self):
                    mailer.send(self.owner)
                    return build_message(self)


            def build_message(account: Account) -> str:
                return os.path.join("a", "b")
            """;

        var result = new PythonSymbolExtractor().Extract("app/accounts/account.py", source);

        Assert.Equal("python", result.Language);
        Assert.Equal(
            [
                "class Account 7-13",
                "method Account.__init__ 8-9",
                "method Account.notify 11-13",
                "function build_message 16-17"
            ],
            Symbols(result));
        Assert.Equal("class Account(User, metaclass=Meta)", result.Symbols[0].Signature);
        Assert.Equal("def build_message(account: Account) -> str", result.Symbols[3].Signature);

        var imports = result.Edges.Where(e => e.Kind == CodeEdgeKinds.Imports).Select(e => $"{e.Target} => {e.TargetPath ?? "-"}").ToArray();
        Assert.Equal(
            ["os => py:os", "app.core.config => py:app/core/config", ".models => app/accounts/models", "app.services => py:app/services"],
            imports);
        Assert.Equal(["Account -> User @7"], Edges(result, CodeEdgeKinds.Inherits));
        Assert.Equal(
            ["Account.notify -> send @12", "Account.notify -> build_message @13", "build_message -> join @17"],
            Edges(result, CodeEdgeKinds.Calls));
        Assert.Equal(
            ["Account.__init__ -> Owner @8", "build_message -> Account @16"],
            Edges(result, CodeEdgeKinds.References));
    }

    [Fact]
    public void NonAsciiSource_KeepsNamesAndLinesIntact()
    {
        const string source = "// çğışöü İstanbul 😀\nclass Şeker { void Çalış(int a) { Koş(); } }";

        var result = new CSharpSymbolExtractor().Extract("a.cs", source);

        Assert.Equal(["class Şeker 2-2", "method Şeker.Çalış 2-2"], Symbols(result));
        Assert.Equal(["Şeker.Çalış -> Koş @2"], Edges(result, CodeEdgeKinds.Calls));
    }

    [Fact]
    public void UnsupportedLanguage_UsesRegexDeclarations_AndUnknownFilesGetNoSymbols()
    {
        var registry = SymbolExtractorRegistry.CreateDefault();

        var go = registry.Extract("cmd/main.go", "package main\n\nfunc Run() {}\n\ntype x int\nstruct Server {}\n");
        Assert.Equal("other", go.Language);
        Assert.Equal(["function Run 3-3", "struct Server 6-6"], Symbols(go));
        Assert.DoesNotContain(go.Edges, e => e.Kind != CodeEdgeKinds.Defines);

        var text = registry.Extract("README.md", "# class Fake\nfunction nope()");
        Assert.Empty(text.Symbols);
        Assert.Null(registry.LastGrammarFailure);
    }

    /// <summary>
    /// Hostile input made of nothing but opening brackets: parsing and walking must finish and must not overflow
    /// the stack. At the scanner's 1 MB limit the file goes to the regex fallback; at the tree-sitter limit it
    /// goes through tree-sitter. The bound is deliberately generous for slow, busy CI machines.
    /// </summary>
    [Theory]
    [InlineData("a.cs", "((((((((")]
    [InlineData("a.ts", "[[[[{{((")]
    [InlineData("a.py", "((((([[[[")]
    [InlineData("a.js", "a?b:c?")]
    [InlineData("b.cs", "class A { void M() { if (x) { ")]
    public void HostileFile_FinishesAndStaysBounded_AtBothSizeLimits(string path, string unit)
    {
        var registry = SymbolExtractorRegistry.CreateDefault();
        foreach (var length in new[] { SymbolExtractorRegistry.MaxTreeSitterChars, 1_000_000 })
        {
            var source = string.Concat(Enumerable.Repeat(unit, length / unit.Length));

            var watch = Stopwatch.StartNew();
            var result = registry.Extract(path, source);
            watch.Stop();

            _output.WriteLine($"HOSTILE {path} {source.Length} chars: {watch.ElapsedMilliseconds} ms");
            Assert.True(result.Symbols.Count <= ExtractionSink.MaxSymbols);
            Assert.True(result.Edges.Count <= ExtractionSink.MaxEdges);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"{path} ({source.Length} chars) took {watch.Elapsed}");
        }
    }

    [Fact]
    public void FileAboveTheTreeSitterLimit_IsStillIndexed_WithTheRegexFallback()
    {
        var registry = SymbolExtractorRegistry.CreateDefault();
        var padding = new string(' ', SymbolExtractorRegistry.MaxTreeSitterChars);
        var result = registry.Extract("big.cs", "public class Generated\n{\n}\n" + padding);

        Assert.Contains(result.Symbols, s => s.Name == "Generated");
        Assert.Null(registry.LastGrammarFailure);
    }

    [Fact]
    public void NamesAndSignaturesFromFiles_AreCappedAndSingleLine()
    {
        var longName = new string('A', 5000);
        var result = new CSharpSymbolExtractor().Extract("a.cs", $"class {longName}\n{{\n void M(\n int a,\n int b) {{ }}\n}}");

        Assert.All(result.Symbols, s =>
        {
            Assert.True(s.Name.Length <= ExtractionSink.MaxNameLength);
            Assert.True(s.Signature.Length <= ExtractionSink.MaxSignatureLength);
            Assert.DoesNotContain('\n', s.Signature);
        });
        Assert.Equal("void M( int a, int b)", result.Symbols.Single(s => s.Name == "M").Signature);
    }
}
