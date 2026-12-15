namespace EsCode.Application.Services.Guards;

/// <summary>
/// The Windows part of <see cref="StrictSafeCommands"/> (PowerShell and cmd names, case-insensitive), with the same
/// strictness as on POSIX: fixed flags only, no recursion, file operands inside the workspace. Classified per dialect:
/// under cmd, every token starting with <c>/</c> or <c>-</c> is a switch (normalised to lower-case <c>/x</c> and
/// rejected unless allowlisted) and no operand may contain <c>/</c> (cmd reads switches inside words, <c>dir foo/s</c>);
/// under PowerShell, <c>dir</c>/<c>type</c> are Get-ChildItem/Get-Content and take PowerShell parameters only (a
/// <c>/x</c> word is a path, which is never relative). The unknown dialect must be safe under both; POSIX never matches.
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
    public static List<string>? Operands(string program, List<string> args, ShellDialect dialect)
    {
        switch (dialect)
        {
            case ShellDialect.Posix:
                return null;
            case ShellDialect.Unknown:
                var asCmd = Operands(program, args, ShellDialect.Cmd);
                var asPowerShell = Operands(program, args, ShellDialect.PowerShell);
                return asCmd is null || asPowerShell is null ? null : asCmd.Union(asPowerShell).ToList();
        }

        bool cmd = dialect == ShellDialect.Cmd;
        return program.ToLowerInvariant() switch
        {
            "dir" when cmd => CmdStyle(args, DirFlags, requireOperand: false, defaultOperand: "."),
            "dir" => Named(args, ChildItemSwitches, valueParameters: [], requireOperand: false, defaultOperand: "."),
            "type" when cmd => CmdStyle(args, [], requireOperand: true),
            "type" => Named(args, [], valueParameters: ContentCounts, requireOperand: true),
            "findstr" => Findstr(args),
            "where" => args.All(a => !a.StartsWith('-') && !a.StartsWith('/') && !a.Contains('/')) ? [] : null,
            "cd" => args.Count == 0 ? [] : null,
            "get-location" or "gl" when !cmd => args.Count == 0 ? [] : null,
            "get-childitem" or "gci" when !cmd => Named(args, ChildItemSwitches, valueParameters: [], requireOperand: false, defaultOperand: "."),
            "get-content" or "gc" when !cmd => Named(args, [], valueParameters: ContentCounts, requireOperand: true),
            "select-string" or "sls" when !cmd => SelectString(args),
            _ => null
        };
    }

    /// <summary>A cmd switch: any token starting with <c>/</c> or <c>-</c>, as lower-case <c>/x</c>.</summary>
    private static string? Switch(string token) =>
        token.Length > 1 && token[0] is '/' or '-' ? "/" + token[1..].ToLowerInvariant() : null;

    private static List<string>? CmdStyle(List<string> args, HashSet<string> flags, bool requireOperand, string? defaultOperand = null)
    {
        var operands = new List<string>();
        foreach (var a in args)
        {
            if (Switch(a) is { } sw)
            {
                if (!flags.Contains(sw)) return null;
                continue;
            }
            if (a.Contains('/') || !StrictSafeCommands.IsRelativePath(a)) return null;
            operands.Add(a);
        }
        if (operands.Count == 0)
        {
            if (requireOperand) return null;
            if (defaultOperand is not null) operands.Add(defaultOperand);
        }
        return operands;
    }

    /// <summary>findstr.exe parses <c>/x</c> and <c>-x</c> switches (any case) in both shells; the pattern may not look like one.</summary>
    private static List<string>? Findstr(List<string> args)
    {
        var rest = new List<string>();
        foreach (var a in args)
        {
            if (Switch(a) is { } sw)
            {
                if (!FindstrFlags.Contains(sw)) return null;
                continue;
            }
            rest.Add(a);
        }
        if (rest.Count < 2) return null;
        var files = rest.Skip(1).ToList();
        return files.All(f => !f.Contains('/') && StrictSafeCommands.IsRelativePath(f)) ? files : null;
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
