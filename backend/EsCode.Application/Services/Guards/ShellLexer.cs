using System.Text;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Splits a command line the way POSIX sh and PowerShell would, closely enough to find every simple command it
/// runs (issue #52): separators <c>; &amp;&amp; || | &amp;</c>, line breaks and parentheses end a command; single and
/// double quotes and backslash escapes are removed; output redirections are collected per command; command
/// substitutions (<c>$( … )</c>, backticks) are returned separately because the shell runs them too.
/// What <c>#</c>, backslash, single quotes, backticks and <c>^</c> mean depends on the <see cref="ShellDialect"/>.
/// It is deliberately conservative: anything it cannot balance (an unclosed quote or substitution) fails the parse,
/// and the caller then has to assume the worst.
/// </summary>
public static class ShellLexer
{
    private enum Pending { None, Truncate, Append, InputFile, HereDoc, HereDocTabs, HereString }

    public static ShellParseResult Parse(string? commandLine, ShellDialect dialect = ShellDialect.Unknown)
    {
        var state = new LexState(commandLine ?? string.Empty, dialect);
        return state.Run() ? new ShellParseResult(true, state.Segments, state.Substitutions) : ShellParseResult.Failed;
    }

    private sealed class LexState
    {
        private readonly string _s;
        private readonly ShellDialect _dialect;
        private readonly StringBuilder _word = new();
        private readonly StringBuilder _alt = new();
        private readonly List<ShellWord> _words = new();
        private readonly List<ShellRedirect> _redirects = new();
        private bool _inWord, _quoted, _glob, _expansion, _altDiffers;
        private Pending _pending;
        private int _segmentStart;
        private string? _stdin;
        private ShellWord? _inputFile;
        private bool _pipedIn;
        private readonly List<(string Tag, bool StripTabs, int Segment)> _hereDocs = new();

        public LexState(string s, ShellDialect dialect)
        {
            _s = s;
            _dialect = dialect;
        }

        private bool Posixish => _dialect is ShellDialect.Posix or ShellDialect.Unknown;

        public List<ShellSegment> Segments { get; } = new();
        public List<string> Substitutions { get; } = new();

        public bool Run()
        {
            int i = 0;
            while (i < _s.Length)
            {
                int? next = Step(i);
                if (next is null) return false;
                i = next.Value;
            }
            if (!EndSegment(_s.Length) || _hereDocs.Count > 0) return false;
            for (int k = 0; k < Segments.Count; k++)
            {
                if (Segments[k].PipeSource is int source) Segments[k] = Segments[k] with { PipedFrom = Segments[source] };
            }
            return true;
        }

        /// <summary>Consumes the token at <paramref name="i"/>; returns the next index, or null when the line cannot be parsed.</summary>
        private int? Step(int i)
        {
            char c = _s[i];
            char n = i + 1 < _s.Length ? _s[i + 1] : '\0';
            switch (c)
            {
                case ' ' or '\t':
                    EndWord();
                    return i + 1;
                case '\n':
                    if (!EndSegment(i)) return null;
                    return _hereDocs.Count > 0 ? ReadHereDocs(i + 1) : i + 1;
                case '\r' or ';' or '(' or ')':
                    return EndSegment(i) ? i + 1 : null;
                case '|':
                    if (!EndSegment(i, pipe: n != '|')) return null;
                    return n is '|' or '&' ? i + 2 : i + 1;
                case '&':
                    if (n == '>')
                    {
                        EndWord();
                        bool append = i + 2 < _s.Length && _s[i + 2] == '>';
                        _pending = append ? Pending.Append : Pending.Truncate;
                        return i + (append ? 3 : 2);
                    }
                    if (!EndSegment(i)) return null;
                    return n == '&' ? i + 2 : i + 1;
                case '>':
                    return Redirect(i, n);
                case '<':
                    EndWord();
                    int j = i;
                    while (j < _s.Length && _s[j] == '<') j++;
                    bool tabs = j - i == 2 && j < _s.Length && _s[j] == '-';
                    _pending = (j - i) switch { 1 => Pending.InputFile, 2 => tabs ? Pending.HereDocTabs : Pending.HereDoc, _ => Pending.HereString };
                    return tabs ? j + 1 : j;
                case '\'' when _dialect != ShellDialect.Cmd:
                    return SingleQuoted(i);
                case '"':
                    return DoubleQuoted(i);
                case '$' when _dialect != ShellDialect.Cmd:
                    return Dollar(i, n);
                case '`' when _dialect == ShellDialect.PowerShell:
                    _quoted = true;
                    if (n != '\0') Append(n);
                    return i + 2;
                case '`' when Posixish:
                    return Backtick(i);
                case '^' when _dialect == ShellDialect.Cmd:
                    _quoted = true;
                    if (n != '\0') Append(n);
                    return i + 2;
                case '\\':
                    return Backslash(i, n);
                case '#' when !_inWord && _dialect is ShellDialect.Posix or ShellDialect.PowerShell:
                    int end = _s.IndexOf('\n', i);
                    return end < 0 ? _s.Length : end;
                case '%':
                    if (_dialect != ShellDialect.PowerShell && IsPercentVariable(i)) _expansion = true;
                    Append(c);
                    return i + 1;
                case '~' when !_inWord:
                    _expansion = true;
                    Append(c);
                    return i + 1;
                case '*' or '?' or '[':
                    _glob = true;
                    Append(c);
                    return i + 1;
                default:
                    Append(c);
                    return i + 1;
            }
        }

        private int Redirect(int i, char n)
        {
            // "2>" / "1>" / "*>" (PowerShell): the digits before '>' name a stream, not a word.
            if (_inWord && !_quoted && _word.Length > 0 && (_word.ToString().All(char.IsAsciiDigit) || _word.ToString() == "*"))
            {
                ResetWord();
            }
            else
            {
                EndWord();
            }

            int j = i + 1;
            bool append = false;
            if (n == '>') { append = true; j++; }
            else if (n == '|') { j++; }

            // ">&2", "2>&1", ">&-": duplicating a stream writes no file. ">&file" (bash) writes to "file".
            if (j < _s.Length && _s[j] == '&')
            {
                int k = j + 1;
                while (k < _s.Length && (char.IsAsciiDigit(_s[k]) || _s[k] == '-')) k++;
                if (k > j + 1 && (k == _s.Length || char.IsWhiteSpace(_s[k]) || _s[k] is ';' or '|' or '&' or ')' or '>' or '<'))
                {
                    return k;
                }
                j++;
            }

            _pending = append ? Pending.Append : Pending.Truncate;
            return j;
        }

        private int? SingleQuoted(int i)
        {
            int close = _s.IndexOf('\'', i + 1);
            if (close < 0) return null;
            _inWord = true;
            _quoted = true;
            _word.Append(_s, i + 1, close - i - 1);
            _alt.Append(_s, i + 1, close - i - 1);
            return close + 1;
        }

        private int? DoubleQuoted(int i)
        {
            _inWord = true;
            _quoted = true;
            int j = i + 1;
            while (j < _s.Length)
            {
                char c = _s[j];
                if (c == '"') return j + 1;
                if (c == '\\' && Posixish && j + 1 < _s.Length && _s[j + 1] is '"' or '\\' or '$' or '`')
                {
                    Append(_s[j + 1]);
                    j += 2;
                    continue;
                }
                if (c == '`' && _dialect == ShellDialect.PowerShell && j + 1 < _s.Length)
                {
                    Append(_s[j + 1]);
                    j += 2;
                    continue;
                }
                if (c == '$' && _dialect != ShellDialect.Cmd)
                {
                    var next = Dollar(j, j + 1 < _s.Length ? _s[j + 1] : '\0');
                    if (next is null) return null;
                    j = next.Value;
                    continue;
                }
                if (c == '`' && Posixish)
                {
                    var next = Backtick(j);
                    if (next is null) return null;
                    j = next.Value;
                    continue;
                }
                Append(c);
                j++;
            }
            return null;
        }

        private int? Dollar(int i, char n)
        {
            _expansion = true;
            if (n == '(')
            {
                int close = FindClosingParen(i + 2);
                if (close < 0) return null;
                Substitutions.Add(_s[(i + 2)..close]);
                _inWord = true;
                return close + 1;
            }
            Append('$');
            return i + 1;
        }

        private int? Backtick(int i)
        {
            int close = _s.IndexOf('`', i + 1);
            if (close < 0)
            {
                // PowerShell escape character with nothing to pair with: take the next character literally.
                if (i + 1 < _s.Length) Append(_s[i + 1]);
                return i + 2;
            }
            Substitutions.Add(_s[(i + 1)..close]);
            _expansion = true;
            _inWord = true;
            return close + 1;
        }

        private int Backslash(int i, char n)
        {
            if (n is '\n') return i + 2;
            if (_dialect is ShellDialect.PowerShell or ShellDialect.Cmd || n == '\0')
            {
                Append('\\');
                return i + 1;
            }

            // POSIX: a backslash escapes any character ("r\m" is "rm"). Unknown dialect: the same, but the literal
            // reading (a Windows path such as "src\app.js") is kept as the alternative for existence checks.
            _quoted = true;
            _word.Append(n);
            _alt.Append('\\').Append(n);
            _altDiffers |= _dialect == ShellDialect.Unknown;
            _inWord = true;
            return i + 2;
        }

        private int FindClosingParen(int start)
        {
            int depth = 1;
            char quote = '\0';
            for (int j = start; j < _s.Length; j++)
            {
                char c = _s[j];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c is '\'' or '"') quote = c;
                else if (c == '(') depth++;
                else if (c == ')' && --depth == 0) return j;
            }
            return -1;
        }

        /// <summary>Reads the bodies of the here-documents opened on the line that just ended; null when one is not terminated.</summary>
        private int? ReadHereDocs(int start)
        {
            int position = start;
            foreach (var (tag, stripTabs, segment) in _hereDocs)
            {
                var body = new StringBuilder();
                while (true)
                {
                    if (position >= _s.Length) return null;
                    int lineEnd = _s.IndexOf('\n', position);
                    if (lineEnd < 0) lineEnd = _s.Length;
                    var line = _s[position..lineEnd].TrimEnd('\r');
                    position = Math.Min(lineEnd + 1, _s.Length);
                    if ((stripTabs ? line.TrimStart('\t') : line) == tag) break;
                    body.Append(line).Append('\n');
                }
                if (segment < Segments.Count) Segments[segment] = Segments[segment] with { StdinText = body.ToString() };
            }
            _hereDocs.Clear();
            _segmentStart = position;
            return position;
        }

        private bool IsPercentVariable(int i)
        {
            int j = i + 1;
            while (j < _s.Length && (char.IsLetterOrDigit(_s[j]) || _s[j] == '_')) j++;
            return j > i + 1 && j < _s.Length && _s[j] == '%';
        }

        private void Append(char c)
        {
            _word.Append(c);
            _alt.Append(c);
            _inWord = true;
        }

        private void EndWord()
        {
            if (!_inWord) return;
            var word = new ShellWord(_word.ToString(), _quoted, _glob, _expansion, _altDiffers ? _alt.ToString() : null);
            switch (_pending)
            {
                case Pending.Truncate or Pending.Append:
                    _redirects.Add(new ShellRedirect(word, _pending == Pending.Append));
                    break;
                case Pending.InputFile:
                    _inputFile = word;
                    break;
                case Pending.HereString:
                    _stdin = word.Text;
                    break;
                case Pending.HereDoc or Pending.HereDocTabs:
                    _hereDocs.Add((word.Text, _pending == Pending.HereDocTabs, Segments.Count));
                    break;
                default:
                    _words.Add(word);
                    break;
            }
            _pending = Pending.None;
            ResetWord();
        }

        private void ResetWord()
        {
            _word.Clear();
            _alt.Clear();
            _inWord = _quoted = _glob = _expansion = _altDiffers = false;
        }

        private bool EndSegment(int end, bool pipe = false)
        {
            EndWord();
            if (_pending != Pending.None) return false;
            if (_words.Count > 0 || _redirects.Count > 0 || _stdin is not null || _inputFile is not null)
            {
                Segments.Add(new ShellSegment(
                    _words.ToList(), _redirects.ToList(), _s[_segmentStart..end].Trim(), _stdin, _inputFile,
                    _pipedIn && Segments.Count > 0 ? Segments.Count - 1 : null));
            }
            _pipedIn = pipe;
            _stdin = null;
            _inputFile = null;
            _words.Clear();
            _redirects.Clear();
            _segmentStart = Math.Min(end + 1, _s.Length);
            return true;
        }
    }
}
