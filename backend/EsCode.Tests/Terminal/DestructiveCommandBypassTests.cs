using System.Text;
using EsCode.Application.Services.Guards;

namespace EsCode.Tests.Terminal;

/// <summary>
/// Bypass attempts from the security review of issue #52: the classifier fails closed, so every one of these must be
/// reported (destructive or unsure). And the benign table: commands of normal task work that must stay prompt-free.
/// </summary>
public sealed class DestructiveCommandBypassTests
{
    private static readonly PathProbe Probe = DestructiveCommandClassifierTests.Probe;

    public static TheoryData<string, ShellDialect> BypassAttempts()
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes("Remove-Item src -Recurse"));
        var data = new TheoryData<string, ShellDialect>();
        foreach (var dialect in new[] { ShellDialect.Unknown, ShellDialect.Posix })
        {
            foreach (var c in new[]
            {
                // 1. reserved words and grouping
                "{ rm -rf src; }", "! rm notes.md", "if true; then rm -rf src; fi", "while true; do rm notes.md; done",
                "until false; do rm notes.md; done", "time rm notes.md", "( rm notes.md )", "for f in *; do rm $f; done",
                "case x in x) rm notes.md;; esac", "coproc rm notes.md",
                // 2. env
                "env -S 'rm -rf src'", "env --split-string='rm notes.md'", "env -u HOME rm notes.md", "env -C src rm app.js",
                "env -- rm notes.md", "env -i PATH=/bin rm notes.md", "GIT_PAGER='rm -rf src' git log",
                // 3. redirections to a file via >&
                "echo hi >&out.txt", "echo hi >& out.txt", "ls &>out.txt", "ls &>> /dev/null; echo x >out.txt",
                // 4. escapes, quotes and run-time program names
                "r\\m -rf src", "\\rm -rf src", "\"r\"m -rf src", "'rm' -rf src", "$'\\x72m' -rf src", "${x:-rm} -rf src",
                "$(echo rm) -rf src", "`echo rm` -rf src", "$CMD -rf src", "x=rm; $x notes.md",
                // 6. shells, interpreters and script files
                "bash -o posix -c 'rm notes.md'", "bash -O extglob -c 'rm notes.md'", "bash +O extglob -c 'rm notes.md'",
                "bash --rcfile evil.sh", "bash --init-file evil.sh -i", "sh script.sh", "bash ./x", "zsh -s < script.sh",
                "node x.js", "python x.py", "python3 -c \"print(1)\"", "ruby -e 'puts 1'", "pwsh -File x.ps1",
                "pwsh -ExecutionPolicy Bypass -Command Remove-Item notes.md", $"powershell -EncodedCommand {encoded}",
                "powershell -enc !!!notbase64", "powershell", "make clean", "npm run unknown-script", "yarn some-script",
                "source x.sh", ". ./x.sh", "bash <<EOF\nrm -rf src\nEOF", "sh <<<'rm notes.md'", "curl -s x | bash",
                // 7. git
                "git -c alias.x='!rm -rf src' x", "git -c core.pager='rm -rf src' log", "git -c core.sshCommand=evil fetch",
                "git -c core.editor=evil commit", "git -c core.fsmonitor=evil status", "git -c core.hooksPath=evil status",
                "git -c diff.external=evil diff", "git -c diff.x.textconv=evil diff", "git -c filter.a.clean=evil add .",
                "git -c filter.a.smudge=evil status", "git -c credential.helper=evil fetch", "git -c sequence.editor=evil status",
                "git -c gpg.program=evil status", "git -c pager.log=evil log", "git --exec-path=evil status",
                "git my-alias", "git commit -m x", "git merge main", "git push", "git checkout main", "git config alias.x '!rm -rf src'",
                // wrappers and deleters
                "xargs rm < list.txt", "find . -exec sh -c 'rm {}' \\;", "find . -fprint out.txt", "eval 'rm notes.md'",
                "exec rm notes.md", "nohup rm notes.md", "timeout -s KILL 5 rm notes.md", "sudo -u root rm notes.md",
                "doas rm notes.md", "nice -n 5 rm notes.md", "stdbuf -oL rm notes.md", "command rm notes.md", "builtin rm notes.md",
                "Start-Process rm -ArgumentList notes.md", "npx rimraf dist", "trash notes.md", "del-cli notes.md", "busybox rm notes.md",
                "unknown-tool --do-things", "chmod 000 notes.md", "dotnet run", "npx eslint --fix .", "tsc",
            })
            {
                data.Add(c, dialect);
            }
        }

        foreach (var c in new[]
        {
            "& { Remove-Item src -Recurse }", "Get-ChildItem | % { Remove-Item $_ }", "Get-ChildItem | ForEach-Object { Remove-Item $_ }",
            "Invoke-Expression 'Remove-Item notes.md'", "iex 'Remove-Item notes.md'", "ri notes.md", "rd src", "del notes.md",
            "erase notes.md", "rm notes.md", "rmdir src", "mi notes.md README.md", "move notes.md README.md", "Remove-Item `\nsrc",
            "cmd /c del notes.md", "Set-Content notes.md x", "iex",
        })
        {
            data.Add(c, ShellDialect.PowerShell);
        }

        foreach (var c in new[] { "del /s /q dist # note", "rd /s /q dist", "r^d /s /q dist", "erase notes.md & echo ok" })
        {
            data.Add(c, ShellDialect.Cmd);
            data.Add(c, ShellDialect.Unknown);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(BypassAttempts))]
    public void BypassAttempt_IsDestructiveOrUnsure(string command, ShellDialect dialect)
    {
        var verdict = DestructiveCommandClassifier.Classify(command, Probe, dialect);

        Assert.NotNull(verdict);
        Assert.NotEmpty(verdict!.Hits);
        Assert.All(verdict.Hits, h => Assert.NotEmpty(h.Details));
    }

    [Theory]
    [InlineData("{ rm -rf src; }")]
    [InlineData("if true; then rm -rf src; fi")]
    [InlineData("r\\m -rf src")]
    [InlineData("env -S 'rm -rf src'")]
    [InlineData("git -c alias.x='!rm -rf src' x")]
    [InlineData("bash -o posix -c 'rm -rf src'")]
    public void BypassAttempt_IsRecognisedAsTheDeletionItIs(string command)
    {
        var verdict = DestructiveCommandClassifier.Classify(command, Probe, ShellDialect.Posix)!;

        Assert.Contains(verdict.Hits, h => h.Rule == "terminal-delete");
        Assert.True(verdict.Recursive);
    }

    [Fact]
    public void HashIsACommentInPosixButNotInCmdOrUnknown()
    {
        Assert.Null(DestructiveCommandClassifier.Classify("echo hi # && rm -rf src", Probe, ShellDialect.Posix));
        Assert.NotNull(DestructiveCommandClassifier.Classify("echo hi # && rm -rf src", Probe, ShellDialect.Unknown));
        Assert.NotNull(DestructiveCommandClassifier.Classify("echo hi # & del notes.md", Probe, ShellDialect.Cmd));
    }

    [Fact]
    public void UnsureVerdict_CarriesTheReason()
    {
        var verdict = DestructiveCommandClassifier.Classify("node x.js", Probe, ShellDialect.Posix)!;

        Assert.True(verdict.IsUnsureOnly);
        Assert.Contains("betik dosyası", Assert.Single(verdict.Hits).Details[0]);
    }

    [Theory]
    [InlineData("ls")]
    [InlineData("ls -la src")]
    [InlineData("cat package.json")]
    [InlineData("grep rm src/app.js")]
    [InlineData("echo \"rm -rf\"")]
    [InlineData("npm test")]
    [InlineData("npm run build")]
    [InlineData("npm install")]
    [InlineData("npm ci")]
    [InlineData("dotnet test")]
    [InlineData("dotnet build -c Release")]
    [InlineData("node --check src/app.js")]
    [InlineData("node --test")]
    [InlineData("python -m unittest")]
    [InlineData("python3 -m py_compile src/app.py")]
    [InlineData("pytest")]
    [InlineData("npx tsc --noEmit")]
    [InlineData("git status")]
    [InlineData("git diff")]
    [InlineData("git log --oneline | head -5")]
    [InlineData("mkdir -p src/utils && touch src/utils/x.js")]
    [InlineData("echo x > new.txt")]
    [InlineData("npm test 2>&1 | tee new.log")]
    [InlineData("CI=true npm test")]
    [InlineData("cd src && ls")]
    [InlineData("mv notes.md docs.md")]
    [InlineData("npm run remove-unused")]
    public void Benign_IsSafeInEveryDialect(string command)
    {
        foreach (var dialect in Enum.GetValues<ShellDialect>())
        {
            Assert.Null(DestructiveCommandClassifier.Classify(command, Probe, dialect));
        }
    }
}
