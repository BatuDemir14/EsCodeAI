namespace EsCode.Tests.CodeIndex;

/// <summary>A small four-language project written into a folder, used by the index tests.</summary>
internal static class SampleProject
{
    public static void WriteTo(string root)
    {
        Write(root, "src/Shapes/IShape.cs", """
            namespace Shapes;

            public interface IShape
            {
                double Area();
            }
            """);
        Write(root, "src/Shapes/Circle.cs", """
            namespace Shapes;

            public sealed class Circle : IShape
            {
                public double Radius { get; set; }

                public double Area() => MathHelper.Square(Radius) * 3.14;
            }
            """);
        Write(root, "src/Shapes/MathHelper.cs", """
            namespace Shapes;

            public static class MathHelper
            {
                public static double Square(double value) => value * value;
            }
            """);
        Write(root, "src/Shapes/Canvas.cs", """
            using System.Collections.Generic;

            namespace Shapes;

            public class Canvas
            {
                private readonly List<IShape> _shapes = new();

                public void Add(IShape shape) => _shapes.Add(shape);

                public Circle NewCircle() => new Circle();
            }
            """);
        Write(root, "web/src/http.ts", """
            export interface HttpOptions {
              retries: number;
            }

            export function request(url: string, options: HttpOptions): Promise<string> {
              return fetch(url).then((r) => r.text());
            }
            """);
        Write(root, "web/src/api.ts", """
            import { request, HttpOptions } from './http';

            export class ApiClient {
              load(id: string): Promise<string> {
                const options: HttpOptions = { retries: 1 };
                return request('/items/' + id, options);
              }
            }
            """);
        Write(root, "web/src/App.tsx", """
            import { ApiClient } from './api';

            export function App() {
              const client = new ApiClient();
              return <main>{client.load('1')}</main>;
            }
            """);
        Write(root, "web/scripts/build.js", """
            const { run } = require('./runner');

            function build() {
              return run('vite');
            }

            module.exports = { build };
            """);
        Write(root, "web/scripts/runner.js", """
            function run(command) {
              return command;
            }

            module.exports = { run };
            """);
        Write(root, "tools/models.py", """
            class Report:
                def render(self):
                    return "report"
            """);
        Write(root, "tools/export.py", """
            from .models import Report


            class CsvReport(Report):
                def render(self):
                    return format_rows(self)


            def format_rows(report: Report) -> str:
                return ""
            """);
        Write(root, "docs/notes.md", "# Notes\nclass NotCode\n");
        Write(root, "cmd/main.go", "package main\n\nfunc Serve() {}\n");
    }

    public static void Write(string root, string relativePath, string content)
    {
        var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public static void Delete(string root, string relativePath) =>
        File.Delete(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
}
