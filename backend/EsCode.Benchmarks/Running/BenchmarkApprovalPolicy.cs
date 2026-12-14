using EsCode.Application.Services;
using EsCode.Benchmarks.Verification;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// The approval policy of a benchmark run. The application's own command-safety analysis and approval gate
/// stay on (terminal policy "ask", empty user allowlist), so every command that is not one of the
/// application's read-only inspection commands asks for approval. Nobody is there to answer, so this policy
/// answers instead:
/// <list type="bullet">
/// <item>approved once: a single simple command (no pipes, redirects, variables, <c>;</c> or <c>&amp;</c>)
/// whose program is the task's toolchain (<c>node</c>, or <c>python</c> / <c>python3</c>), whose options are
/// on the short list below, and whose other arguments are workspace-relative names (a name may be wrapped in
/// double quotes when it contains nothing but safe characters);</item>
/// <item>of those, a command that EXECUTES a file (<c>node x.js</c>, <c>python x.py</c>, <c>-m unittest</c>,
/// <c>--test</c>) is treated like inline code, because the agent wrote the file: it is approved only when
/// running agent-written code was explicitly enabled for the run. Pure syntax checks
/// (<c>node --check</c>, <c>python -m py_compile</c>) execute nothing and need no such permission;</item>
/// <item>denied, and counted as "approval needed": everything else (package installs, network tools, shells,
/// absolute paths, <c>..</c>, inline code such as <c>-e</c> / <c>-c</c>).</item>
/// </list>
/// What this policy does NOT provide: containment. The argument checks only decide which command line is
/// started. Once agent-written code runs, it runs as an ordinary process of the current user: it can use the
/// network and read or write any file the user can, whatever its arguments were. The runner starts approved
/// commands without a shell, with a scrubbed environment, a timeout and a process-tree kill
/// (see <see cref="BenchmarkTerminalService"/>), and nothing more.
/// </summary>
public sealed class BenchmarkApprovalPolicy
{
    public const string AgentCodeNotEnabledReason =
        "it executes agent-written code, which was not enabled for this run (--allow-agent-code)";

    private static readonly Dictionary<string, string[]> AllowedOptions = new(StringComparer.Ordinal)
    {
        ["node"] = ["--check", "--test"],
        ["python"] = ["-B", "-u", "-m"],
        ["python3"] = ["-B", "-u", "-m"]
    };

    /// <summary>Modules <c>python -m</c> may run.</summary>
    private static readonly string[] AllowedPythonModules = ["unittest", "py_compile"];

    private readonly HashSet<string> _programs;

    public BenchmarkApprovalPolicy(IEnumerable<string> allowedPrograms, bool allowAgentCode)
    {
        _programs = new HashSet<string>(allowedPrograms, StringComparer.Ordinal);
        AllowAgentCode = allowAgentCode;
    }

    /// <summary>The policy of a task: only its toolchain's executables may run.</summary>
    public static BenchmarkApprovalPolicy ForToolchain(string toolchain, bool allowAgentCode) =>
        new(ToolchainLocator.CommandsOf(toolchain), allowAgentCode);

    public IReadOnlyCollection<string> AllowedPrograms => _programs;

    /// <summary>Whether commands that execute a file the agent wrote may be approved.</summary>
    public bool AllowAgentCode { get; }

    public bool IsAllowed(string? commandLine, out string reason) => TryParse(commandLine, out _, out reason);

    /// <summary>
    /// The decision plus, when approved, the argument array to start (program first). The runner starts
    /// exactly this array without a shell, so what was checked is what runs.
    /// </summary>
    public bool TryParse(string? commandLine, out IReadOnlyList<string> arguments, out string reason)
    {
        arguments = [];
        var words = (commandLine ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Unquote).ToArray();
        if (words.Length == 0 || !ShellCommandSafety.IsSingleSimpleCommand(string.Join(' ', words)))
        {
            reason = "not a single simple command";
            return false;
        }

        var program = words[0];
        if (!_programs.Contains(program))
        {
            reason = $"program '{program}' is not on the benchmark allowlist";
            return false;
        }

        var options = AllowedOptions.TryGetValue(program, out var known) ? known : [];
        for (int i = 1; i < words.Length; i++)
        {
            var word = words[i];
            if (word.StartsWith('-'))
            {
                if (!options.Contains(word, StringComparer.Ordinal))
                {
                    reason = $"option '{word}' is not on the benchmark allowlist";
                    return false;
                }
                if (word == "-m" && (i + 1 >= words.Length || !AllowedPythonModules.Contains(words[i + 1], StringComparer.Ordinal)))
                {
                    reason = "python -m may only run unittest or py_compile";
                    return false;
                }
            }
            else if (LeavesWorkspace(word))
            {
                reason = $"argument '{word}' is not a workspace-relative path";
                return false;
            }
        }

        if (!AllowAgentCode && ExecutesCode(words))
        {
            reason = AgentCodeNotEnabledReason;
            return false;
        }

        arguments = words;
        reason = "allowlisted toolchain command";
        return true;
    }

    /// <summary>
    /// True unless the command is one of the two forms that only parse files:
    /// <c>node --check &lt;files&gt;</c> and <c>python [-B] [-u] -m py_compile &lt;files&gt;</c>.
    /// </summary>
    public static bool ExecutesCode(IReadOnlyList<string> words)
    {
        var options = words.Skip(1).Where(w => w.StartsWith('-')).ToList();
        if (words[0] == "node")
        {
            return !(options.Count > 0 && options.All(o => o == "--check"));
        }

        int module = words.ToList().IndexOf("-m");
        return !(module > 0 && module == LastOptionIndex(words) && module + 1 < words.Count && words[module + 1] == "py_compile");
    }

    private static int LastOptionIndex(IReadOnlyList<string> words)
    {
        for (int i = words.Count - 1; i > 0; i--)
        {
            if (words[i].StartsWith('-')) return i;
        }
        return -1;
    }

    /// <summary>
    /// <c>"name.js"</c> is the same literal as <c>name.js</c> in both shells when nothing but safe characters is
    /// inside the quotes (the application's own syntax check quotes file names this way). Any other use of
    /// quotes stays in the word and fails the safe-character check.
    /// </summary>
    private static string Unquote(string word) =>
        word.Length > 2 && word[0] == '"' && word[^1] == '"' && ShellCommandSafety.IsSingleSimpleCommand(word[1..^1])
            ? word[1..^1]
            : word;

    /// <summary>Absolute paths, <c>..</c> segments and <c>//host</c> paths, also as an option value.</summary>
    private static bool LeavesWorkspace(string argument) =>
        argument.Contains("//", StringComparison.Ordinal) ||
        argument.Split('=', ',').Any(value => value.StartsWith('/') || value.Split('/').Any(segment => segment == ".."));
}
