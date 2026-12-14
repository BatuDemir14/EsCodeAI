using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Fake language server for tests. Every line of an opened or changed document that contains "ERROR" yields one
// error diagnostic (and "WARN" one warning) at that line. Flags:
//   --hang                 never answers initialize
//   --silent               answers, but never publishes diagnostics
//   --crash-on-open        exits with code 3 on the first didOpen
//   --outside              also publishes diagnostics for a file outside the workspace
//   --pid-file <path>      writes its process id to <path> on start
var flags = new HashSet<string>(args, StringComparer.Ordinal);
var pidIndex = Array.IndexOf(args, "--pid-file");
if (pidIndex >= 0 && pidIndex + 1 < args.Length)
{
    File.WriteAllText(args[pidIndex + 1], Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
}

var input = Console.OpenStandardInput();
var output = Console.OpenStandardOutput();

while (true)
{
    var body = ReadMessage(input);
    if (body is null) return 0;
    var message = JsonNode.Parse(body)!.AsObject();
    var method = message["method"]?.GetValue<string>();
    var id = message["id"];

    switch (method)
    {
        case "initialize" when flags.Contains("--hang"):
            break;
        case "initialize":
            Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = new JsonObject { ["capabilities"] = new JsonObject { ["textDocumentSync"] = 1 } } });
            // Like real servers, ask the client for configuration once (the client must answer).
            Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 9001, ["method"] = "workspace/configuration", ["params"] = new JsonObject { ["items"] = new JsonArray(new JsonObject()) } });
            break;
        case "shutdown":
            Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = null });
            break;
        case "exit":
            return 0;
        case "textDocument/didOpen" when flags.Contains("--crash-on-open"):
            return 3;
        case "textDocument/didOpen":
        case "textDocument/didChange":
            if (flags.Contains("--silent")) break;
            var document = message["params"]!["textDocument"]!;
            var uri = document["uri"]!.GetValue<string>();
            var text = method == "textDocument/didOpen"
                ? document["text"]!.GetValue<string>()
                : message["params"]!["contentChanges"]![0]!["text"]!.GetValue<string>();
            Publish(uri, text);
            if (flags.Contains("--outside"))
            {
                Publish(new Uri(Path.Combine(Path.GetTempPath(), "outside-" + Guid.NewGuid().ToString("N"), "x.ts")).AbsoluteUri, "ERROR elsewhere");
            }
            break;
    }
}

void Publish(string uri, string text)
{
    var diagnostics = new JsonArray();
    var lines = text.Split('\n');
    for (int i = 0; i < lines.Length; i++)
    {
        int column = lines[i].IndexOf("ERROR", StringComparison.Ordinal);
        int severity = 1;
        if (column < 0)
        {
            column = lines[i].IndexOf("WARN", StringComparison.Ordinal);
            severity = 2;
        }
        if (column < 0) continue;
        diagnostics.Add(new JsonObject
        {
            ["range"] = new JsonObject
            {
                ["start"] = new JsonObject { ["line"] = i, ["character"] = column },
                ["end"] = new JsonObject { ["line"] = i, ["character"] = column + 5 }
            },
            ["severity"] = severity,
            ["code"] = severity == 1 ? 9999 : 8888,
            ["source"] = "fake",
            ["message"] = severity == 1 ? $"Fake error on line {i + 1}" : $"Fake warning on line {i + 1}"
        });
    }
    Send(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["method"] = "textDocument/publishDiagnostics",
        ["params"] = new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics }
    });
}

void Send(JsonObject message)
{
    var body = Encoding.UTF8.GetBytes(message.ToJsonString());
    var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
    output.Write(header);
    output.Write(body);
    output.Flush();
}

static string? ReadMessage(Stream stream)
{
    int length = -1;
    var line = new StringBuilder();
    while (true)
    {
        int b = stream.ReadByte();
        if (b < 0) return null;
        if (b == '\n')
        {
            var header = line.ToString().TrimEnd('\r');
            line.Clear();
            if (header.Length == 0) break;
            var colon = header.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && header[..colon].Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(header[(colon + 1)..].Trim(), CultureInfo.InvariantCulture);
            }
            continue;
        }
        line.Append((char)b);
    }

    var buffer = new byte[length];
    int read = 0;
    while (read < length)
    {
        int n = stream.Read(buffer, read, length - read);
        if (n <= 0) return null;
        read += n;
    }
    return Encoding.UTF8.GetString(buffer);
}
