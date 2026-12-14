using System.Text;

namespace EsCode.Application.Services.Guards;

/// <summary>
/// Splits a command line the way POSIX sh and PowerShell would, closely enough to find every simple command it
/// runs (issue #52): separators <c>; &amp;&amp; || | &amp;</c>, line breaks and parentheses end a command; single and
/// double quotes and backslash escapes are removed; output redirections are collected per command; command
/// substitutions (<c>$( … )</c>, backticks) are returned separately because the shell runs them too.
/// It is deliberately conservative: anything it cannot balance (an unclosed quote or substitution) fails the parse,
/// and the caller then has to assume the worst.
/// </summary>
public static class ShellLexer
{
    private enum Pending { None, Truncate, Append, Input }

    public static ShellParseResult Parse(string? commandLine)
    {
        var state = new LexState(commandLine ?? string.Empty);
        return state.Run() ? new ShellParseResult(true, state.Segments, state.Substitutions) : ShellParseResult.Failed;
    }

    private sealed class LexState
    {
        private readonly string _s;
        private readonly StringBuilder _word = new();
        private readonly List<ShellWord> _words = new();
        private readonly List<ShellRedirect> _redirects = new();
        private bool _inWord, _quoted, _glob, _expansion;
        private Pending _pending;
        private int _segmentStart;

        public LexState(string s) => _s = s;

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
            return EndSegment(_s.Length);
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
                case '\n' or '\r' or ';' or '(' or ')':
                    return EndSegment(i) ? i + 1 : null;
                case '|':
                    if (!EndSegment(i)) return null;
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
                    _pending = Pending.Input;
                    int j = i;
                    while (j < _s.Length && _s[j] == '<') j++;
                    return j;
                case '\'':
                    return SingleQuoted(i);
                case '"':
                    return DoubleQuoted(i);
                case '$':
                    return Dollar(i, n);
                case '`':
                    return Backtick(i);
                case '\\':
                    return Backslash(i, n);
                case '#' when !_inWord:
                    int end = _s.IndexOf('\n', i);
                    return end < 0 ? _s.Length : end;
                case '%':
                    if (IsPercentVariable(i)) _expansion = true;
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

            // ">&2", "2>&1", ">&-": duplicating a stream writes no file.
            if (j < _s.Length && _s[j] == '&')
            {
                j++;
                while (j < _s.Length && (char.IsAsciiDigit(_s[j]) || _s[j] == '-')) j++;
                return j;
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
                if (c == '\\' && j + 1 < _s.Length && _s[j + 1] is '"' or '\\' or '$' or '`')
                {
                    _word.Append(_s[j + 1]);
                    j += 2;
                    continue;
                }
                if (c == '$')
                {
                    var next = Dollar(j, j + 1 < _s.Length ? _s[j + 1] : '\0');
                    if (next is null) return null;
                    j = next.Value;
                    continue;
                }
                if (c == '`')
                {
                    var next = Backtick(j);
                    if (next is null) return null;
                    j = next.Value;
                    continue;
                }
                _word.Append(c);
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
            // "\;" "\ " "\$" "\"" are escapes; "src\app" and "\rm" keep the backslash (Windows paths, alias bypass).
            if (n != '\0' && !char.IsLetterOrDigit(n) && n is not ('.' or '_' or '-' or '\\'))
            {
                _quoted = true;
                Append(n);
                return i + 2;
            }
            Append('\\');
            return i + 1;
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

        private bool IsPercentVariable(int i)
        {
            int j = i + 1;
            while (j < _s.Length && (char.IsLetterOrDigit(_s[j]) || _s[j] == '_')) j++;
            return j > i + 1 && j < _s.Length && _s[j] == '%';
        }

        private void Append(char c)
        {
            _word.Append(c);
            _inWord = true;
        }

        private void EndWord()
        {
            if (!_inWord) return;
            var word = new ShellWord(_word.ToString(), _quoted, _glob, _expansion);
            switch (_pending)
            {
                case Pending.Truncate or Pending.Append:
                    _redirects.Add(new ShellRedirect(word, _pending == Pending.Append));
                    break;
                case Pending.Input:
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
            _inWord = _quoted = _glob = _expansion = false;
        }

        private bool EndSegment(int end)
        {
            EndWord();
            if (_pending != Pending.None) return false;
            if (_words.Count > 0 || _redirects.Count > 0)
            {
                Segments.Add(new ShellSegment(_words.ToList(), _redirects.ToList(), _s[_segmentStart..end].Trim()));
            }
            _words.Clear();
            _redirects.Clear();
            _segmentStart = Math.Min(end + 1, _s.Length);
            return true;
        }
    }
}
