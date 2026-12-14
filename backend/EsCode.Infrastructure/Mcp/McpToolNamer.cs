using System.Security.Cryptography;
using System.Text;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Names MCP tools for the model as <c>mcp__&lt;server&gt;__&lt;tool&gt;</c>, within the rules every supported provider
/// accepts (<c>^[a-zA-Z0-9_-]{1,64}$</c>): other characters become <c>_</c>, an over-long name is shortened and
/// given a hash of the original, and a name already taken (compared case-insensitively, like the tool broker) gets
/// <c>_2</c>, <c>_3</c>, ... in input order, so the same input always yields the same names.
/// </summary>
internal static class McpToolNamer
{
    public const int MaxLength = 64;
    private const string Prefix = "mcp__";
    private const string Separator = "__";

    public static IReadOnlyList<string> Assign(IReadOnlyList<(string Server, string Tool)> tools)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(tools.Count);
        foreach (var (server, tool) in tools)
        {
            var name = Build(server, tool);
            var unique = name;
            for (var n = 2; !taken.Add(unique); n++)
            {
                var suffix = "_" + n;
                unique = (name.Length + suffix.Length > MaxLength ? name[..(MaxLength - suffix.Length)] : name) + suffix;
            }
            result.Add(unique);
        }
        return result;
    }

    public static string Build(string server, string tool)
    {
        var s = Sanitize(server);
        var t = Sanitize(tool);
        var name = Prefix + s + Separator + t;
        if (name.Length <= MaxLength) return name;

        var hash = "_" + Hash(server + "\0" + tool);
        if (s.Length > 16) s = s[..16];
        var room = MaxLength - Prefix.Length - Separator.Length - s.Length - hash.Length;
        if (t.Length > room) t = t[..Math.Max(1, room)];
        return Prefix + s + Separator + t + hash;
    }

    public static string Sanitize(string part)
    {
        var sb = new StringBuilder(part.Length);
        foreach (var c in part.Trim())
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_');
        }
        return sb.Length == 0 ? "x" : sb.ToString();
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..6];
}
