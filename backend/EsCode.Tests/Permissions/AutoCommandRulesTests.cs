using EsCode.Application.Models;
using EsCode.Application.Services.Guards;
using EsCode.Application.Services.Permissions;

namespace EsCode.Tests.Permissions;

/// <summary>The rules layer of Auto mode for terminal commands (issue #55): it can only make a command stricter.</summary>
public sealed class AutoCommandRulesTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "escode-auto-rules");

    private static readonly CommandAssessment Clean = new(CommandSafety.NeedsApproval, [], null);

    private static string? Reason(string command, params string[] written) =>
        AutoCommandRules.AskReason(Clean, command, [Root], written);

    [Theory]
    [InlineData("echo one; echo two")]
    [InlineData("npm run lint -- --fix")]
    [InlineData("node scripts/build.js")]
    [InlineData("git log --oneline 2>/dev/null")]
    public void OrdinaryCommands_PassTheRules(string command) => Assert.Null(Reason(command));

    [Theory]
    [InlineData("node ../outside.js")]
    [InlineData("cat ~/notes.txt")]
    [InlineData("cp build/out.js $HOME/bin/")]
    [InlineData("node --require=/etc/preload.js app.js")]
    public void PathsOutsideTheWorkspace_Ask(string command) => Assert.Contains("çalışma alanı dışındaki", Reason(command));

    [Fact]
    public void AbsolutePathsInsideTheWorkspace_Pass() => Assert.Null(Reason($"node {Path.Combine(Root, "tools", "gen.js")}"));

    [Theory]
    [InlineData("node -e \"require('dotenv').config()\" .env")]
    [InlineData("cat .env.local")]
    [InlineData("scp deploy.sh user@host:~/.ssh/authorized_keys")]
    [InlineData("openssl rsa -in server.key")]
    public void SecretFiles_Ask(string command) => Assert.NotNull(Reason(command));

    [Fact]
    public void GuardFindings_AlwaysAsk()
    {
        var withHit = new CommandAssessment(CommandSafety.NeedsApproval, [new GuardRuleHit("sql-write", "Veritabanı yazma", ["UPDATE users SET a = 1 WHERE id = 2"])], null);
        Assert.Contains("sql-write", AutoCommandRules.AskReason(withHit, "psql -c \"UPDATE users SET a = 1 WHERE id = 2\"", [Root], []));
    }

    [Theory]
    [InlineData("npm test", "src/cart.test.js")]
    [InlineData("dotnet test", "tests/Shop.Tests/CartTests.cs")]
    [InlineData("pytest -q", "tests/test_cart.py")]
    [InlineData("go test ./...", "cart_test.go")]
    [InlineData("npx vitest run", "src/__tests__/cart.ts")]
    public void TestsTheAgentWroteThisTurn_Ask(string command, string writtenTest) =>
        Assert.Contains("testler", Reason(command, "src/cart.js", writtenTest));

    [Fact]
    public void TestsAfterSourceOnlyChanges_Pass() => Assert.Null(Reason("npm test", "src/cart.js", "src/latest.js"));

    [Theory]
    [InlineData("node tools/gen.js", "tools/gen.js")]
    [InlineData("python3 ./scripts/seed.py --dry-run", "scripts/seed.py")]
    [InlineData("bash setup.sh", "app:setup.sh")]
    public void RunningAFileTheAgentWroteThisTurn_Asks(string command, string written) =>
        Assert.Contains("yazdığı bir dosya", Reason(command, written));

    [Theory]
    [InlineData("src/cart.test.js", true)]
    [InlineData("src/cart.spec.ts", true)]
    [InlineData("pkg/cart_test.go", true)]
    [InlineData("tests/helpers.py", true)]
    [InlineData("Shop.Tests/CartTests.cs", true)]
    [InlineData("src/CartTest.java", true)]
    [InlineData("src/cart.js", false)]
    [InlineData("src/latest.js", false)]
    [InlineData("src/contest.ts", false)]
    public void TestFiles_AreRecognised(string path, bool expected) => Assert.Equal(expected, AgentWrittenCode.IsTestFile(path));
}
