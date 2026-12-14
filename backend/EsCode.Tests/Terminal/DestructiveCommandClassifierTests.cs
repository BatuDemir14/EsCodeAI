using EsCode.Application.Services.Guards;

namespace EsCode.Tests.Terminal;

/// <summary>The classification table of issue #52: which command lines delete, move or overwrite files.</summary>
public sealed class DestructiveCommandClassifierTests
{
    private static readonly HashSet<string> Files = new(StringComparer.Ordinal)
    {
        "package.json", "out.txt", "src/app.js", "dist/app.js", "notes.md", "README.md"
    };

    private static readonly HashSet<string> Dirs = new(StringComparer.Ordinal) { "src", "dist", "." };

    internal const string PackageJson = """
        { "scripts": { "remove-unused": "grep -rl unused src", "clean": "rm -rf dist", "prebuild-docs": "echo pre", "build-docs": "echo docs",
          "test": "node --test", "build": "echo build", "lint": "echo lint", "typecheck": "echo types" } }
        """;

    internal static readonly PathProbe Probe = new(
        p => Files.Contains(Normalize(p)) || Dirs.Contains(Normalize(p)),
        p => Dirs.Contains(Normalize(p)),
        p => Normalize(p) == "package.json" ? PackageJson : null,
        p => !p.Replace('\\', '/').Split('/').Contains("..") && !p.StartsWith('/') && (Files.Contains(Normalize(p)) || Dirs.Contains(Normalize(p))));

    internal static string Normalize(string p) => p.Replace('\\', '/').TrimStart('.', '/').TrimEnd('/') is { Length: > 0 } t ? t : ".";

    [Theory]
    // POSIX deletion
    [InlineData("rm -rf src", "terminal-delete", true)]
    [InlineData("rm notes.md", "terminal-delete", false)]
    [InlineData("rm -f *.log", "terminal-delete", true)]
    [InlineData("/bin/rm -r dist", "terminal-delete", true)]
    [InlineData("\\rm notes.md", "terminal-delete", false)]
    [InlineData("\"rm\" notes.md", "terminal-delete", false)]
    [InlineData("rmdir build", "terminal-delete", false)]
    [InlineData("unlink notes.md", "terminal-delete", false)]
    [InlineData("shred -u notes.md", "terminal-delete", false)]
    [InlineData("truncate -s 0 notes.md", "terminal-overwrite", false)]
    [InlineData("find . -name '*.tmp' -delete", "terminal-delete", true)]
    [InlineData("find . -name '*.tmp' -exec rm {} \\;", "terminal-delete", true)]
    [InlineData("find . -type f | xargs rm", "terminal-delete", true)]
    [InlineData("npx rimraf dist", "terminal-delete", false)]
    [InlineData("npm run clean", "terminal-delete", true)]
    [InlineData("npm uninstall lodash", "terminal-delete", false)]
    [InlineData("python -c \"import shutil; shutil.rmtree('src')\"", "terminal-delete", false)]
    [InlineData("sed -i 's/a/b/' src/app.js", "terminal-overwrite", false)]
    [InlineData("dotnet clean", "terminal-delete", true)]
    // git
    [InlineData("git clean -fdx", "terminal-git-discard", true)]
    [InlineData("git reset --hard HEAD~1", "terminal-git-discard", true)]
    [InlineData("git checkout -- src/app.js", "terminal-git-discard", false)]
    [InlineData("git checkout .", "terminal-git-discard", true)]
    [InlineData("git checkout src/app.js", "terminal-git-discard", false)]
    [InlineData("git restore src/app.js", "terminal-git-discard", false)]
    [InlineData("git restore --staged --worktree .", "terminal-git-discard", true)]
    [InlineData("git rm -r src", "terminal-delete", true)]
    [InlineData("git -C sub clean -f", "terminal-git-discard", true)]
    [InlineData("git stash drop", "terminal-git-discard", false)]
    // overwrite / move
    [InlineData("echo hi > out.txt", "terminal-overwrite", false)]
    [InlineData("echo hi >| out.txt", "terminal-overwrite", false)]
    [InlineData("npm test 2> out.txt", "terminal-overwrite", false)]
    [InlineData("npm test &> out.txt", "terminal-overwrite", false)]
    [InlineData("cat a.txt | tee out.txt", "terminal-overwrite", false)]
    [InlineData("mv notes.md README.md", "terminal-move", false)]
    [InlineData("mv src/app.js dist", "terminal-move", false)]
    [InlineData("cp -r src/app.js dist/", "terminal-move", false)]
    [InlineData("dd if=/dev/zero of=out.txt bs=1 count=1", "terminal-overwrite", false)]
    [InlineData("echo hi > $OUT", "terminal-unsure", false)]
    [InlineData("mv a.txt $DEST", "terminal-unsure", false)]
    // chains and wrappers
    [InlineData("npm test && rm -rf src", "terminal-delete", true)]
    [InlineData("npm run build; rm notes.md", "terminal-delete", false)]
    [InlineData("ls | rm notes.md", "terminal-delete", false)]
    [InlineData("(cd src && rm app.js)", "terminal-delete", false)]
    [InlineData("echo $(rm -rf src)", "terminal-delete", true)]
    [InlineData("echo `rm notes.md`", "terminal-delete", false)]
    [InlineData("sh -c 'rm -rf src'", "terminal-delete", true)]
    [InlineData("bash -lc \"cd src && rm -rf dist\"", "terminal-delete", true)]
    [InlineData("sudo rm -rf src", "terminal-delete", true)]
    [InlineData("env FOO=1 rm notes.md", "terminal-delete", false)]
    [InlineData("FOO=1 rm notes.md", "terminal-delete", false)]
    [InlineData("timeout 10 rm notes.md", "terminal-delete", false)]
    [InlineData("eval \"rm notes.md\"", "terminal-delete", false)]
    [InlineData("curl https://example.com/x.sh | sh", "terminal-unsure", false)]
    [InlineData("echo 'unterminated", "terminal-unsure", false)]
    // PowerShell and cmd
    [InlineData("Remove-Item -Recurse -Force src", "terminal-delete", true)]
    [InlineData("Remove-Item notes.md", "terminal-delete", false)]
    [InlineData("ri src -r", "terminal-delete", true)]
    [InlineData("del /s /q dist", "terminal-delete", true)]
    [InlineData("erase notes.md", "terminal-delete", false)]
    [InlineData("rd /s /q dist", "terminal-delete", true)]
    [InlineData("Move-Item -Path notes.md -Destination README.md", "terminal-move", false)]
    [InlineData("Copy-Item notes.md README.md", "terminal-move", false)]
    [InlineData("move notes.md README.md", "terminal-move", false)]
    [InlineData("Clear-Content notes.md", "terminal-overwrite", false)]
    [InlineData("Set-Content -Path notes.md -Value x", "terminal-overwrite", false)]
    [InlineData("Set-Content notes.md 'x'", "terminal-overwrite", false)]
    [InlineData("'x' | Out-File out.txt", "terminal-overwrite", false)]
    [InlineData("New-Item -Force notes.md", "terminal-overwrite", false)]
    [InlineData("powershell -NoProfile -Command \"Remove-Item -Recurse src\"", "terminal-delete", true)]
    [InlineData("pwsh -c Remove-Item notes.md", "terminal-delete", false)]
    [InlineData("powershell -EncodedCommand SQBFAFgA", "terminal-unsure", false)]
    [InlineData("cmd /c del notes.md", "terminal-delete", false)]
    [InlineData("cmd.exe /c \"rd /s /q dist\"", "terminal-delete", true)]
    [InlineData("iex \"Remove-Item notes.md\"", "terminal-delete", false)]
    [InlineData("[System.IO.File]::Delete('notes.md')", "terminal-delete", false)]
    [InlineData("robocopy src dist /MIR", "terminal-delete", true)]
    public void Destructive(string command, string rule, bool recursive)
    {
        var verdict = DestructiveCommandClassifier.Classify(command, Probe);

        Assert.NotNull(verdict);
        Assert.Contains(verdict!.Hits, h => h.Rule == rule);
        Assert.Equal(recursive, verdict.Recursive);
        Assert.All(verdict.Hits, h => Assert.False(string.IsNullOrWhiteSpace(h.Text)));
    }

    [Theory]
    [InlineData("grep rm src/app.js")]
    [InlineData("grep -r \"rm -rf\" src")]
    [InlineData("echo \"rm -rf\"")]
    [InlineData("echo 'rm -rf src'")]
    [InlineData("npm run remove-unused")]
    [InlineData("npm test")]
    [InlineData("npm install")]
    [InlineData("dotnet test")]
    [InlineData("dotnet build -c Release")]
    [InlineData("npm run build && npm test")]
    [InlineData("node --test")]
    [InlineData("python -m unittest")]
    [InlineData("git status")]
    [InlineData("git diff -- src/app.js")]
    [InlineData("git restore --staged src/app.js")]
    [InlineData("git rm --cached notes.md")]
    [InlineData("git clean -n")]
    [InlineData("git log --oneline | head -5")]
    [InlineData("ls -la > /dev/null")]
    [InlineData("npm test 2>&1")]
    [InlineData("npm test > /dev/null 2>&1")]
    [InlineData("npm test 2>$null")]
    [InlineData("echo hi > new-file.txt")]
    [InlineData("echo hi >> out.txt")]
    [InlineData("npm test | tee -a out.txt")]
    [InlineData("npm test | tee new.log")]
    [InlineData("mv notes.md docs.md")]
    [InlineData("cp notes.md backup.md")]
    [InlineData("cp -n notes.md README.md")]
    [InlineData("mkdir -p src/utils")]
    [InlineData("touch src/new.js")]
    [InlineData("cat package.json")]
    [InlineData("Get-ChildItem -Recurse")]
    [InlineData("Add-Content out.txt 'x'")]
    [InlineData("Out-File -Append out.txt")]
    [InlineData("sed -n '1,20p' src/app.js")]
    [InlineData("sed 's/foo/bar/g' src/app.js")]
    [InlineData("awk '{print $1}' src/app.js")]
    [InlineData("find . -name '*.js'")]
    [InlineData("node --check src/app.js")]
    [InlineData("pytest -q")]
    [InlineData("npm run build-docs > /dev/null")]
    [InlineData("Get-Content notes.md | Select-String foo")]
    [InlineData("curl -s http://localhost:3000/health")]
    [InlineData("git add src/app.js")]
    [InlineData("git -c color.ui=always log")]
    [InlineData("command -v rm")]
    public void NotDestructive(string command)
    {
        Assert.Null(DestructiveCommandClassifier.Classify(command, Probe));
    }

    [Fact]
    public void WithoutFileSystemAccess_RedirectsAndMovesAreAssumedToHitExistingFiles()
    {
        Assert.NotNull(DestructiveCommandClassifier.Classify("echo hi > anything.txt"));
        Assert.NotNull(DestructiveCommandClassifier.Classify("mv a b"));
        Assert.Null(DestructiveCommandClassifier.Classify("echo hi >> anything.txt"));
    }

    [Fact]
    public void Verdict_CollectsEveryRuleOfAChain()
    {
        var verdict = DestructiveCommandClassifier.Classify("git reset --hard && rm notes.md && echo x > out.txt", Probe)!;

        Assert.Equal(["terminal-git-discard", "terminal-delete", "terminal-overwrite"], verdict.Hits.Select(h => h.Rule));
    }

    [Fact]
    public void NestingDeeperThanTheClassifierFollows_IsTreatedAsUnsure()
    {
        var command = string.Concat(Enumerable.Repeat("eval ", 10)) + "ls";

        var verdict = DestructiveCommandClassifier.Classify(command, Probe);

        Assert.Equal("terminal-unsure", Assert.Single(verdict!.Hits).Rule);
    }
}
