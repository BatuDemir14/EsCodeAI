using System.Text;
using EsCode.Application.Services.Guards;

namespace EsCode.Tests.Terminal;

/// <summary>
/// Bypass attempts from all security reviews of issue #52: none of them may ever come out safe (they must be asked
/// or refused). And the benign table: the strict safe set and entry points, which must stay prompt-free.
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
                // third review: here-docs with substitutions, sed/awk/rg/tree/curl options, entry-point extras, paths
                "cat <<EOF\n$(rm -rf src)\nEOF", "cat <<EOF\n`rm -rf src`\nEOF", "sed -n '1e rm -rf src' notes.md", "sed 'w out.txt' notes.md",
                "sed -e 'r /etc/passwd' notes.md", "sed -n 1p notes.md", "awk -v x=1 '{print}' notes.md", "awk -f prog.awk notes.md",
                "awk '{print}' '{system(\"rm x\")}' notes.md", "rg --pre ./evil foo", "rg foo", "tree -o out.txt", "tree",
                "curl -o out.txt http://x", "curl -K cfg http://x", "curl http://localhost:3000", "go test -toolexec ./evil ./...",
                "go test ./... -exec ./evil", "dotnet build -o /tmp/x", "dotnet test --settings evil.runsettings", "npm test --config x",
                "npm test -- --watch", "npm run build -- --outDir /", "pytest --rootdir=/ -p evil", "pytest /etc", "cargo test --config x",
                "./ls", "/tmp/x/cat notes.md", "./cat notes.md", "bin/grep foo notes.md", "find . -name '*.js'", "xargs echo",
                "printf 'DEL\\x45TE FROM t' | psql", "echo -e 'DROP\\x20TABLE t' | psql", "psql -c '\\! rm -rf src'", "psql -c '\\o out.txt'",
                "psql -c '\\copy t to out.csv'", "psql -c '\\i evil.sql'", "mysql --init-command='DROP TABLE t' -e 'SELECT 1'",
                "PSQLRC=evil psql -c 'SELECT 1'", "MYSQL_HOME=x mysql -e 'SELECT 1'", "mysql --defaults-file=x -e 'SELECT 1'",
                "sudo -s", "doas -s", "LESSOPEN='|rm -rf src' less notes.md", "GIT_PROXY_COMMAND=evil git fetch", "PERL5OPT=-Mevil perl x",
                "RUBYOPT=-revil ruby x", "NPM_CONFIG_SCRIPT_SHELL=evil npm test", "git log -O evil", "git diff --output=x",
                "git diff --ext-diff", "git log --exec=x", "git fetch --upload-pack=evil", "git branch -D main", "git tag -d v1",
                "git remote rm origin", "git -c core.pager=x log", "git -C .. status", "git status --porcelain=v2 x", "cat /etc/passwd",
                "cat ../secret.txt", "cat ~/.ssh/id_rsa", "head -n 5 C:/Windows/win.ini", "grep -r foo /", "ls -la /", "ls ..",
                "echo -e x", "echo x > notes.md", "echo $HOME", "cat *.md", "wc -l notes.md | tee out.txt",
                // fourth review: git is never safe (repository config), recursion and paths outside, env, scripts
                "git status", "git diff", "git log --oneline -5", "git show HEAD", "ls -R", "grep -rn foo src", "grep -R foo .",
                "cat missing-link.txt", "ls outside", "export PAGER=evil", "set -o vi", "declare -x A=1", "FOO=1 ls",
                "$env:NODE_OPTIONS='--require evil'; npm test", "[Environment]::SetEnvironmentVariable('A','1')",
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
    public void BypassAttempt_IsNeverSafe(string command, ShellDialect dialect)
    {
        var level = CommandGuard.Assess(command, Probe, dialect).Level;

        Assert.True(level >= CommandSafety.NeedsApproval, $"'{command}' ({dialect}) came out {level}");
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
    public void UnsureFinding_CarriesTheReason()
    {
        var assessment = CommandGuard.Assess("sh x.sh", Probe, ShellDialect.Posix);

        Assert.Equal(CommandSafety.NeedsApproval, assessment.Level);
        Assert.Contains("betik dosyası", Assert.Single(assessment.Hits).Details[0]);
    }

    [Theory]
    [InlineData("ls")]
    [InlineData("ls -la src")]
    [InlineData("pwd")]
    [InlineData("cat package.json")]
    [InlineData("cat -n src/app.js")]
    [InlineData("head -n 20 src/app.js")]
    [InlineData("tail -5 notes.md")]
    [InlineData("wc -l src/app.js notes.md")]
    [InlineData("grep rm src/app.js")]
    [InlineData("echo rm src")]
    [InlineData("echo hello world")]
    public void StrictSafe_RunsWithoutAsking(string command)
    {
        foreach (var dialect in new[] { ShellDialect.Posix, ShellDialect.Unknown })
        {
            Assert.Equal(CommandSafety.Safe, CommandGuard.Assess(command, Probe, dialect).Level);
        }
    }

    [Theory]
    [InlineData("npm test")]
    [InlineData("npm run test")]
    [InlineData("npm run build")]
    [InlineData("npm run lint")]
    [InlineData("npm run typecheck")]
    [InlineData("dotnet build")]
    [InlineData("dotnet build --nologo -v q")]
    [InlineData("dotnet test --no-build --nologo -v q")]
    [InlineData("dotnet test --filter Cart src/Shop.Tests")]
    [InlineData("node --check src/app.js")]
    [InlineData("node --test")]
    [InlineData("python -m unittest")]
    [InlineData("python3 -m py_compile src/app.py")]
    [InlineData("pytest")]
    [InlineData("pytest tests -k cart -q")]
    [InlineData("npx tsc --noEmit")]
    [InlineData("cargo test")]
    [InlineData("go test ./...")]
    public void EntryPoints_AreRecognisedInTheirExactForm(string command) =>
        Assert.Equal(CommandSafety.EntryPoint, CommandGuard.Assess(command, Probe, ShellDialect.Posix).Level);

    [Theory]
    [InlineData("npm install")]
    [InlineData("mkdir -p src/utils && touch src/utils/x.js")]
    [InlineData("echo x > new.txt")]
    [InlineData("mv notes.md docs.md")]
    [InlineData("CI=true npm test")]
    [InlineData("npm run remove-unused")]
    public void OrdinaryWork_NeedsTheNormalApproval_ButIsNotDestructive(string command) =>
        Assert.Equal(CommandSafety.NeedsApproval, CommandGuard.Assess(command, Probe, ShellDialect.Posix).Level);

    [Fact]
    public void Findings_AlwaysWinOverTheUserAllowlistAndThePolicy()
    {
        var settings = new EsCode.Domain.Entities.AppSettings { TerminalApprovalPolicy = "auto_all", CommandAllowlist = ["npm", "psql"] };

        foreach (var command in new[] { "npm run clean", "FOO=1 npm install", "npm install x" })
        {
            var assessment = CommandGuard.Assess(command, Probe, ShellDialect.Posix);
            bool expected = assessment.Hits.Count > 0;
            Assert.Equal(expected, CommandGuard.RequiresApproval(assessment, command, settings));
        }
        Assert.True(CommandGuard.RequiresApproval(CommandGuard.Assess("npm run clean", Probe, ShellDialect.Posix), "npm run clean", settings));
        Assert.Equal(CommandSafety.Forbidden, CommandGuard.Assess("psql -c 'DROP TABLE t'", Probe, ShellDialect.Posix).Level);
    }

    [Theory]
    [InlineData("npm --prefix sub test")]
    [InlineData("npm test -C other")]
    [InlineData("npm run build --workspace pkg")]
    [InlineData("npm run test -w pkg")]
    [InlineData("npm test --workspaces --if-present")]
    [InlineData("pnpm --filter app test")]
    [InlineData("pnpm -r test")]
    [InlineData("pnpm --dir other test")]
    [InlineData("yarn --cwd other test")]
    [InlineData("npm -g test")]
    [InlineData("npm -Cdir test")]
    [InlineData("npm test -wpkg")]
    [InlineData("pnpm -Fapp test")]
    [InlineData("npm --ws test")]
    [InlineData("npm --iwr test")]
    [InlineData("npm --pref other test")]
    [InlineData("npm run build --scripts-prepend-node-path")]
    [InlineData("npm_config_prefix=other npm test")]
    [InlineData("NPM_CONFIG_PREFIX=other npm test")]
    [InlineData("YARN_CWD=other yarn test")]
    [InlineData("PNPM_HOME=x pnpm test")]
    public void PackageManagerLocationFlags_AreUnsure(string command)
    {
        var assessment = CommandGuard.Assess(command, Probe, ShellDialect.Posix);
        Assert.Equal(CommandSafety.NeedsApproval, assessment.Level);
        Assert.Contains(assessment.Hits, h => h.Rule == "terminal-unsure");
    }

    [Fact]
    public void ATestScriptThatDeletes_MakesEvenNpmTestAsk()
    {
        var probe = Probe with { ReadText = p => p == "package.json" ? "{ \"scripts\": { \"test\": \"rm -rf x && node --test\" } }" : null };

        var assessment = CommandGuard.Assess("npm test", probe, ShellDialect.Posix);

        Assert.Equal(CommandSafety.Destructive, assessment.Level);
    }

    [Theory]
    [InlineData("dir", ShellDialect.Cmd)]
    [InlineData("dir /b src", ShellDialect.Cmd)]
    [InlineData("DIR /B", ShellDialect.Cmd)]
    [InlineData("dir -b", ShellDialect.Cmd)]
    [InlineData("type notes.md", ShellDialect.Cmd)]
    [InlineData("findstr /i foo notes.md", ShellDialect.Cmd)]
    [InlineData("findstr -I foo notes.md", ShellDialect.Cmd)]
    [InlineData("where node", ShellDialect.Cmd)]
    [InlineData("cd", ShellDialect.Cmd)]
    [InlineData("dir", ShellDialect.PowerShell)]
    [InlineData("dir -Name src", ShellDialect.PowerShell)]
    [InlineData("type notes.md", ShellDialect.PowerShell)]
    [InlineData("findstr /i foo notes.md", ShellDialect.PowerShell)]
    [InlineData("where node", ShellDialect.PowerShell)]
    [InlineData("cd", ShellDialect.PowerShell)]
    [InlineData("Get-ChildItem", ShellDialect.PowerShell)]
    [InlineData("gci -Name src", ShellDialect.PowerShell)]
    [InlineData("Get-Content notes.md", ShellDialect.PowerShell)]
    [InlineData("gc -Tail 5 notes.md", ShellDialect.PowerShell)]
    [InlineData("Select-String -Pattern foo -Path notes.md", ShellDialect.PowerShell)]
    [InlineData("sls foo notes.md", ShellDialect.PowerShell)]
    [InlineData("Get-Location", ShellDialect.PowerShell)]
    [InlineData("pwd", ShellDialect.PowerShell)]
    [InlineData("dir", ShellDialect.Unknown)]
    [InlineData("type notes.md", ShellDialect.Unknown)]
    public void WindowsReadCommands_AreSafe_OnTheWindowsClassifierPath(string command, ShellDialect dialect) =>
        Assert.Equal(CommandSafety.Safe, CommandGuard.Assess(command, Probe, dialect).Level);

    [Theory]
    [InlineData("findstr -s foo notes.md")]
    [InlineData("findstr /S foo notes.md")]
    [InlineData("findstr -S foo notes.md")]
    [InlineData("findstr /i -foo notes.md")]
    [InlineData("findstr foo -s")]
    [InlineData("dir -s")]
    [InlineData("dir /S")]
    [InlineData("dir foo/s")]
    [InlineData("dir src/s")]
    [InlineData("type -x notes.md")]
    [InlineData("type notes.md/x")]
    [InlineData("where /r src node")]
    [InlineData("where -r src node")]
    [InlineData("type .ENV")]
    [InlineData("type .env.")]
    [InlineData("type ENV~1")]
    [InlineData("type package-lock.json")]
    [InlineData("dir .git")]
    public void CmdSwitchesAndDisguisedSecrets_AreNotSafe(string command)
    {
        foreach (var dialect in new[] { ShellDialect.Cmd, ShellDialect.PowerShell, ShellDialect.Unknown })
        {
            Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, dialect).Level);
        }
    }

    [Theory]
    [InlineData("dir /b")]
    [InlineData("dir /a src")]
    [InlineData("dir /s")]
    public void UnderPowerShell_DirTakesNoCmdSwitches(string command) =>
        Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, ShellDialect.PowerShell).Level);

    [Theory]
    [InlineData("cat .ENV")]
    [InlineData("cat .env.")]
    [InlineData("cat .Env.local")]
    [InlineData("head -n 5 .env")]
    [InlineData("cat ENV~1")]
    [InlineData("cat package-lock.json")]
    [InlineData("ls .git")]
    [InlineData("dir")]
    [InlineData("type notes.md")]
    public void Posix_DisguisedSecretsAndWindowsNames_AreNotSafe(string command) =>
        Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, ShellDialect.Posix).Level);

    [Theory]
    [InlineData("dir /s")]
    [InlineData("dir /s /b src")]
    [InlineData("type .env")]
    [InlineData("type .env.local")]
    [InlineData("Get-Content .env")]
    [InlineData("type missing.txt")]
    [InlineData("Get-ChildItem -Recurse")]
    [InlineData("gci -Force")]
    [InlineData("Get-Content notes.md | Set-Content out.txt")]
    [InlineData("type notes.md > out.txt")]
    [InlineData("findstr /s foo notes.md")]
    [InlineData("findstr foo")]
    [InlineData("cd ..")]
    [InlineData("cd src")]
    [InlineData("Get-Content -Encoding utf8 notes.md")]
    [InlineData("Select-String foo")]
    [InlineData("where -Property x")]
    [InlineData("dir C:")]
    public void WindowsReadCommands_OutsideTheAllowlist_AreNotSafe(string command) =>
        Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, ShellDialect.PowerShell).Level);

    [Theory]
    [InlineData("cat .en*")]
    [InlineData("cat .e?v")]
    [InlineData("head .[e]nv")]
    [InlineData("cat .env{,.local}")]
    [InlineData("grep x *")]
    [InlineData("grep x .en*")]
    [InlineData("wc -l .env*")]
    [InlineData("ls .en*")]
    [InlineData("cat .env./x")]
    [InlineData("cat src/.env./x")]
    [InlineData("cat .env /x")]
    [InlineData("type .en*")]
    [InlineData("type .e?v")]
    [InlineData("findstr x *")]
    [InlineData("findstr x .en*")]
    [InlineData("Get-Content .env*")]
    [InlineData("gc -Path .e?v")]
    [InlineData("Select-String x -Path *")]
    [InlineData("sls x .en*")]
    [InlineData("dir .en*")]
    [InlineData("gci .en*")]
    public void WildcardAndNormalisedSecretOperands_AreNeverSafe(string command)
    {
        foreach (var dialect in Enum.GetValues<ShellDialect>())
        {
            Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, dialect).Level);
        }
    }

    [Theory]
    [InlineData("type notes.md,.env")]
    [InlineData("Get-Content notes.md,.env")]
    [InlineData("type a;.env")]
    [InlineData("type notes.md;type .env")]
    [InlineData("cat notes.md=.env")]
    [InlineData("type notes.md+.env")]
    [InlineData("gc notes.md+.env")]
    [InlineData("cat notes.md,.env")]
    [InlineData("grep x notes.md,.env")]
    [InlineData("findstr x notes.md,.env")]
    [InlineData("Select-String x -Path notes.md,.env")]
    [InlineData("dir src,.git")]
    public void SeparatorsInOperands_AreNeverSafe(string command)
    {
        foreach (var dialect in Enum.GetValues<ShellDialect>())
        {
            Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, dialect).Level);
        }
    }

    [Fact]
    public void ATurkishFileName_StaysSafe()
    {
        const string name = "notlar_ğüş.md";
        var probe = Probe with { IsInsideWorkspace = p => p == name || Probe.IsInsideWorkspace!(p) };

        Assert.Equal(CommandSafety.Safe, CommandGuard.Assess($"cat {name}", probe, ShellDialect.Posix).Level);
        Assert.Equal(CommandSafety.Safe, CommandGuard.Assess($"type {name}", probe, ShellDialect.Cmd).Level);
        Assert.Equal(CommandSafety.Safe, CommandGuard.Assess($"Get-Content {name}", probe, ShellDialect.PowerShell).Level);
    }

    [Theory]
    [InlineData("cat .\uFF45\uFF4E\uFF56")]          // fullwidth ".ｅｎｖ"
    [InlineData("cat .e\u0301nv")]                     // combining acute accent
    [InlineData("\uFF43\uFF41\uFF54 notes.md")]      // fullwidth "ｃａｔ"
    [InlineData("cat .\u0435nv")]                      // Cyrillic е
    [InlineData("cat \u02B0notes.md")]                 // modifier letter
    [InlineData("type .\uFF45\uFF4E\uFF56")]
    [InlineData("Get-Content .e\u0301nv")]
    [InlineData("cat \u0431\u0430\u0433.md")]       // another script
    public void LookAlikesAndOtherScripts_AreNeverSafe(string command)
    {
        foreach (var dialect in Enum.GetValues<ShellDialect>())
        {
            Assert.NotEqual(CommandSafety.Safe, CommandGuard.Assess(command, Probe, dialect).Level);
        }
    }

    [Theory]
    [InlineData(".\uFF45\uFF4E\uFF56")]
    [InlineData(".e\u0301nv")]
    [InlineData(".\u0435nv")]
    [InlineData(".env\u200B")]
    public void LookAlikesThatReachAGuard_AreStillProtected(string path) =>
        Assert.NotNull(ProtectedPaths.RuleFor(path));
}
