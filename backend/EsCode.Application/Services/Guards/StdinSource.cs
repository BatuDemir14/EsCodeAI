namespace EsCode.Application.Services.Guards;

/// <summary>
/// Where the stdin of the command being judged comes from, when that is visible: a here-document or here-string,
/// <c>&lt; file</c> (read when inside the workspace), or a pipe from <c>echo</c>/<c>Write-Output</c> of plain words (no escapes) or
/// <c>cat file</c>. Anything else piped in is invisible.
/// </summary>
internal static class StdinSource
{
    /// <param name="Text">The stdin text when visible.</param>
    /// <param name="Visible">False when there is stdin input whose content cannot be seen.</param>
    /// <param name="Present">False when nothing is fed on stdin (an interactive program).</param>
    public readonly record struct Input(string? Text, bool Visible, bool Present);

    private static readonly HashSet<string> Echoes = new(StringComparer.OrdinalIgnoreCase) { "echo", "write-output", "write" };
    private static readonly HashSet<string> Readers = new(StringComparer.OrdinalIgnoreCase) { "cat", "type", "get-content", "gc" };

    public static Input Resolve(WalkState state)
    {
        var segment = state.Segment;
        if (segment is null) return new Input(null, true, false);
        if (segment.StdinText is not null) return new Input(segment.StdinText, true, true);
        if (segment.InputFile is not null) return ReadFile(segment.InputFile, state);
        if (segment.PipedFrom is not { Words.Count: > 0 } source) return new Input(null, true, false);

        var program = DestructiveCommandClassifier.ProgramName(source.Words[0]);
        var args = source.Words.Skip(1).Where(w => !(w.Text.StartsWith('-') && w.Text.Length <= 3)).ToList();
        // echo/Write-Output of plain words only: escape decoding (echo -e, printf, `n) could produce text that is not visible here.
        if (Echoes.Contains(program) && source.Words.Skip(1).All(a => !a.HasExpansion && !a.Text.StartsWith('-') && !a.Text.Contains('\\') && !a.Text.Contains('`')))
        {
            return new Input(string.Join(' ', args.Select(a => a.Text)), true, true);
        }
        if (Readers.Contains(program))
        {
            if (args.Count == 1) return ReadFile(args[0], state);
            if (args.Count == 0 && source.StdinText is not null) return new Input(source.StdinText, true, true);
        }
        return new Input(null, false, true);
    }

    public static Input ReadFile(ShellWord file, WalkState state)
    {
        if (file.IsUncertain || state.Paths.ReadText is null) return new Input(null, false, true);
        var text = state.Paths.ReadText(file.Text);
        return new Input(text, text is not null, true);
    }
}
