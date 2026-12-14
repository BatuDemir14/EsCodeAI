namespace EsCode.Application.Services.Guards;

/// <summary>
/// The Windows part of <see cref="StrictSafeCommands"/> (PowerShell and cmd names, case-insensitive), with the same
/// strictness as on POSIX: fixed flags only, no recursion, file operands inside the workspace.
/// <list type="bullet">
/// <item><c>dir</c> (<c>/b /w /a /o /on /od /os /q</c>), <c>type</c> (files), <c>findstr</c> (<c>/i /n /l /r /b /e /x /v /m</c>, a
/// pattern and files), <c>where</c> (plain names), <c>cd</c> without arguments;</item>
/// <item><c>Get-ChildItem</c>/<c>gci</c> (<c>-Name -File -Directory -Hidden</c>), <c>Get-Content</c>/<c>gc</c>
/// (<c>-TotalCount/-Head/-First/-Tail/-Last N</c>), <c>Select-String</c>/<c>sls</c> (<c>-Pattern X</c>, <c>-Path F</c>,
/// <c>-SimpleMatch -CaseSensitive -NotMatch -List -Quiet</c>), <c>Get-Location</c>/<c>gl</c>.</item>
/// </list>
/// </summary>
internal static class WindowsSafeCommands
{
    private static readonly HashSet<string> DirFlags = new(StringComparer.OrdinalIgnoreCase) { "/b", "/w", "/a", "/o", "/on", "/od", "/os", "/q" };
    private static readonly HashSet<string> FindstrFlags = new(StringComparer.OrdinalIgnoreCase) { "/i", "/n", "/l", "/r", "/b", "/e", "/x", "/v", "/m" };
    private static readonly HashSet<string> ChildItemSwitches = new(StringComparer.OrdinalIgnoreCase) { "-name", "-file", "-directory", "-hidden" };
    private static readonly HashSet<string> ContentCounts = new(StringComparer.OrdinalIgnoreCase) { "-totalcount", "-head", "-first", "-tail", "-last" };
    private static readonly HashSet<string> SelectStringSwitches = new(StringComparer.OrdinalIgnoreCase) { "-simplematch", "-casesensitive", "-notmatch", "-list", "-quiet" };

    /// <summary>The path operands when the command is a known-safe Windows command with allowed arguments; otherwise null.</summary>
    public static List<string>? Operands(string program, List<string> args) => program.ToLowerInvariant() switch
    {
        "dir" => Plain(args, DirFlags, requireOperand: false, defaultOperand: "."),
        "type" => Plain(args, [], requireOperand: true),
        "findstr" => Findstr(args),
        "where" => args.All(a => !a.StartsWith('-') && !a.StartsWith('/')) ? [] : null,
        "cd" or "get-location" or "gl" => args.Count == 0 ? [] : null,
        "get-childitem" or "gci" => Named(args, ChildItemSwitches, valueParameters: [], requireOperand: false, defaultOperand: "."),
        "get-content" or "gc" => Named(args, [], valueParameters: ContentCounts, requireOperand: true),
        "select-string" or "sls" => SelectString(args),
        _ => null
    };

    private static List<string>? Plain(List<string> args, HashSet<string> flags, bool requireOperand, string? defaultOperand = null)
    {
        var operands = new List<string>();
        foreach (var a in args)
        {
            if (flags.Contains(a)) continue;
            if (!StrictSafeCommands.IsRelativePath(a)) return null;
            operands.Add(a);
        }
        if (operands.Count == 0)
        {
            if (requireOperand) return null;
            if (defaultOperand is not null) operands.Add(defaultOperand);
        }
        return operands;
    }

    private static List<string>? Findstr(List<string> args)
    {
        var rest = args.Where(a => !FindstrFlags.Contains(a)).ToList();
        if (rest.Count < 2 || rest.Any(a => a.StartsWith('/'))) return null;
        var files = rest.Skip(1).ToList();
        return files.All(StrictSafeCommands.IsRelativePath) ? files : null;
    }

    /// <summary>PowerShell parameters: switches, numeric-valued parameters, <c>-Path</c>/<c>-LiteralPath</c> and positional paths.</summary>
    private static List<string>? Named(List<string> args, HashSet<string> switches, HashSet<string> valueParameters, bool requireOperand, string? defaultOperand = null)
    {
        var operands = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (switches.Contains(a)) continue;
            if (valueParameters.Contains(a) && i + 1 < args.Count && args[i + 1].All(char.IsAsciiDigit)) { i++; continue; }
            if ((a.Equals("-path", StringComparison.OrdinalIgnoreCase) || a.Equals("-literalpath", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Count)
            {
                a = args[++i];
            }
            if (a.StartsWith('-') || !StrictSafeCommands.IsRelativePath(a)) return null;
            operands.Add(a);
        }
        if (operands.Count == 0)
        {
            if (requireOperand) return null;
            if (defaultOperand is not null) operands.Add(defaultOperand);
        }
        return operands;
    }

    private static List<string>? SelectString(List<string> args)
    {
        var operands = new List<string>();
        bool pattern = false;
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (SelectStringSwitches.Contains(a)) continue;
            if (a.Equals("-pattern", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count) { i++; pattern = true; continue; }
            if ((a.Equals("-path", StringComparison.OrdinalIgnoreCase) || a.Equals("-literalpath", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Count)
            {
                a = args[++i];
            }
            else if (!pattern && !a.StartsWith('-'))
            {
                pattern = true;
                continue;
            }
            if (a.StartsWith('-') || !StrictSafeCommands.IsRelativePath(a)) return null;
            operands.Add(a);
        }
        return pattern && operands.Count > 0 ? operands : null;
    }
}
