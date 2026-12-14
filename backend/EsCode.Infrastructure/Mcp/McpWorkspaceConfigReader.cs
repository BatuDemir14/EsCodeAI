using System.Text.Json;
using EsCode.Domain.Entities;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Reads <c>.mcp.json</c> at a workspace root (Claude Code format: an <c>mcpServers</c> object of
/// <c>{ type?, command, args, env }</c> or <c>{ type: "http", url, headers }</c>). The file is untrusted project content:
/// it only yields definitions, which never start without the user's approval of their fingerprint. Values are taken
/// literally; <c>${VAR}</c> references are not expanded, so a project file cannot pull the app's environment into a server.
/// </summary>
internal static class McpWorkspaceConfigReader
{
    public const string FileName = ".mcp.json";

    public static List<McpServerDefinition> Read(string root, int maxBytes)
    {
        var path = Path.Combine(root, FileName);
        var info = new FileInfo(path);
        if (!info.Exists) return [];

        McpServerDefinition Broken(string name, string error) => new()
        {
            Key = McpServerFingerprint.WorkspaceKey(root, name),
            Name = name,
            Source = McpServerDefinition.SourceWorkspace,
            Transport = McpServerConfig.TransportStdio,
            WorkspaceRoot = root,
            ConfigPath = path,
            ConfigError = error
        };

        if (info.Length > maxBytes) return [Broken(FileName, $"{FileName} çok büyük ({info.Length} bayt).")];

        JsonElement document;
        try
        {
            document = JsonElement.Parse(File.ReadAllText(path), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 16
            });
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [Broken(FileName, $"{FileName} okunamadı: {ex.Message}")];
        }

        if (document.ValueKind != JsonValueKind.Object ||
            !document.TryGetProperty("mcpServers", out var servers) ||
            servers.ValueKind != JsonValueKind.Object)
        {
            return [Broken(FileName, $"{FileName} içinde 'mcpServers' nesnesi yok.")];
        }

        var result = new List<McpServerDefinition>();
        foreach (var entry in servers.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            result.Add(ParseServer(root, path, entry.Name, entry.Value) ?? Broken(entry.Name, "Sunucu tanımı bir nesne değil."));
        }
        return result;
    }

    private static McpServerDefinition? ParseServer(string root, string path, string name, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;

        var type = ReadString(value, "type")?.Trim().ToLowerInvariant();
        var command = ReadString(value, "command") ?? string.Empty;
        var url = ReadString(value, "url") ?? string.Empty;
        string? error = null;
        string transport;
        if (type is "http" or "streamable-http" || (type is null && command.Length == 0 && url.Length > 0))
        {
            transport = McpServerConfig.TransportHttp;
            if (!McpHttpGuardHandler.IsAllowedUrl(url, out _, out var urlError)) error = urlError;
        }
        else if (type is null or "stdio")
        {
            transport = McpServerConfig.TransportStdio;
            if (string.IsNullOrWhiteSpace(command)) error = "stdio sunucusu için 'command' gerekli.";
        }
        else
        {
            transport = type;
            error = $"'{type}' taşıması desteklenmiyor (stdio ve http desteklenir).";
        }

        var env = ReadMap(value, "env");
        foreach (var envName in env.Keys.Order(StringComparer.Ordinal))
        {
            error ??= McpProcessEnvironment.ValidateName(envName)
                      ?? McpProcessEnvironment.WorkspaceRefusal(envName)
                      ?? McpProcessEnvironment.WorkspaceValueRefusal(envName, env[envName]);
        }
        if (!McpToolSchemaSanitizer.ValidToolName().IsMatch(name))
        {
            error = "Geçersiz sunucu adı: yalnızca harf, rakam, '_', '.', '-' (en fazla 128 karakter) kabul edilir.";
        }

        var headers = ReadMap(value, "headers");
        foreach (var (headerName, headerValue) in headers.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            error ??= McpProcessEnvironment.WorkspaceValueRefusal(headerName, headerValue);
        }

        var args = new List<string>();
        if (value.TryGetProperty("args", out var argsElement))
        {
            if (argsElement.ValueKind != JsonValueKind.Array) error ??= "'args' bir dizi olmalı.";
            else args.AddRange(argsElement.EnumerateArray().Select(a => a.ValueKind == JsonValueKind.String ? a.GetString()! : a.GetRawText()));
        }

        return new McpServerDefinition
        {
            Key = McpServerFingerprint.WorkspaceKey(root, name),
            Name = name,
            Source = McpServerDefinition.SourceWorkspace,
            Transport = transport,
            Command = command,
            Args = args,
            Env = env,
            Url = url,
            Headers = headers,
            WorkspaceRoot = root,
            ConfigPath = path,
            ConfigError = error
        };
    }

    private static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Dictionary<string, string> ReadMap(JsonElement obj, string name)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Object) return map;
        foreach (var p in v.EnumerateObject())
        {
            map[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText();
        }
        return map;
    }
}
