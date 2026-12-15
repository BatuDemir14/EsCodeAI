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
    [InlineData("bash ./tools/setup.sh", "tools/setup.sh")]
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

    [Theory]
    [InlineData("node build.js --out=/etc/x")]
    [InlineData("gcc main.c -o/abs/path")]
    [InlineData("npm install --prefix=..\\x")]
    [InlineData("make -C../..")]
    [InlineData("git -C../.. status")]
    [InlineData("csc /out:C:\\x\\app.exe main.cs")]
    [InlineData("msbuild /p:OutDir=C:\\x\\ app.csproj")]
    [InlineData("tool -Dpaths=src,/etc/passwd")]
    [InlineData("tool --target=fooC:\\x")]
    [InlineData("cc -I/usr/include x.c")]
    [InlineData("tool --root=\\\\server\\share")]
    [InlineData("tool --data=\\abs\\file")]
    [InlineData("tool --map=src:../../outside")]
    [InlineData("OUT=/var/tmp/x node build.js")]
    public void PathsHiddenInOptionValues_Ask(string command) => Assert.Contains("çalışma alanı dışındaki", Reason(command));

    [Theory]
    [InlineData("node build.js --out=dist/app.js")]
    [InlineData("gcc main.c -o build/out")]
    [InlineData("tsc -p tsconfig.json --outDir=dist")]
    [InlineData("npm run lint -- --format=stylish")]
    public void RelativeOptionValuesInsideTheWorkspace_Pass(string command) => Assert.Null(Reason(command));

    [Fact]
    public void AbsoluteOptionValuesInsideTheWorkspace_Pass()
    {
        Assert.Null(Reason($"node build.js --out={Path.Combine(Root, "dist", "app.js")}"));
        Assert.Null(Reason($"tool -o{Path.Combine(Root, "out")}"));
    }

    [Theory]
    [InlineData("npm test", "package.json")]
    [InlineData("npm run build", "package.json")]
    [InlineData("npx jest", "jest.config.js")]
    [InlineData("npx vitest run", "vitest.config.ts")]
    [InlineData("npm test", "src/setupTests.ts")]
    [InlineData("pytest -q", "tests/conftest.py")]
    [InlineData("python -m pytest", "pytest.ini")]
    [InlineData("python3 -m unittest", "pyproject.toml")]
    [InlineData("dotnet test", "Shop.Tests/test.runsettings")]
    [InlineData("dotnet build", "Directory.Build.props")]
    [InlineData("dotnet test", "src/Shop/Shop.csproj")]
    [InlineData("dotnet build", "build/Custom.targets")]
    [InlineData("cargo test", "build.rs")]
    [InlineData("go test ./...", "go.mod")]
    [InlineData("make", "Makefile")]
    [InlineData("./gradlew test", "app/build.gradle.kts")]
    [InlineData("npx tsc --noEmit", "tsconfig.json")]
    public void EntryPointsAfterTheAgentChangedTheirConfigurationOrSetup_Ask(string command, string config) =>
        Assert.Contains("yapılandırma", Reason(command, "src/cart.js", config));

    [Theory]
    [InlineData("npm test")]
    [InlineData("dotnet build")]
    [InlineData("pytest -q")]
    public void EntryPointsAfterOrdinarySourceEdits_Pass(string command) =>
        Assert.Null(Reason(command, "src/cart.js", "src/Shop/Cart.cs", "app/models.py", "README.md"));

    [Theory]
    [InlineData("package.json", true)]
    [InlineData("web/package.json", true)]
    [InlineData("conftest.py", true)]
    [InlineData("Directory.Build.targets", true)]
    [InlineData("Shop.sln", true)]
    [InlineData("src/package.ts", false)]
    [InlineData("docs/makefile-guide.md", false)]
    [InlineData("src/config.js", false)]
    public void ConfigFiles_AreRecognised(string path, bool expected) => Assert.Equal(expected, BuildConfigFiles.IsConfigFile(path));

    public static TheoryData<string> AnyCommand => new()
    {
        "FOO=1 npm test", "env npm test", "npm install", "npx vitest", "cd x && npm test", "dotnet run",
        "python -m pytest", "make", "cargo test", "npm test", "echo report > report.txt"
    };

    [Theory]
    [MemberData(nameof(AnyCommand))]
    public void AfterAConfigWrite_EveryCommandTheRulesSee_Asks(string command) =>
        Assert.Contains("yapılandırma", Reason(command, "src/cart.js", "app:Package.JSON"));

    [Theory]
    [MemberData(nameof(AnyCommand))]
    public void WithoutAConfigWrite_TheRulesAddNothing(string command) =>
        Assert.Null(Reason(command, "src/cart.js", "src/Shop/Cart.cs"));

    [Theory]
    [MemberData(nameof(AnyCommand))]
    public async Task AfterAConfigWrite_NoShortcutSkipsTheQuestion(string command)
    {
        // The evaluator would approve and the user allowlisted the prefix: still asked, and the evaluator is not consulted.
        var evaluator = new ScriptedEvaluator(new PermissionEvaluation(PermissionVerdict.InScopeSafe, "fine"));
        var settings = new EsCode.Domain.Entities.AppSettings
        {
            PermissionEvaluatorModelId = PermissionTestSupport.EvaluatorModel,
            TerminalApprovalPolicy = "auto_all",
            CommandAllowlist = [command.Split(' ')[0]]
        };
        var context = PermissionTestSupport.Context(EsCode.Domain.Enums.PermissionModes.Auto, written: ["jest.config.js"], workspace: Root, settings: settings);
        var policy = new TerminalPermissionPolicy(new AutoModeApprover(evaluator));
        var assessment = EsCode.Infrastructure.Guards.TerminalCommandGate.Assess(command, Root);

        Assert.True(await policy.RequiresApprovalAsync(context, assessment, command, settings, CancellationToken.None));
        Assert.Empty(evaluator.Checks);
    }

    [Theory]
    [InlineData("ls")]
    [InlineData("pwd")]
    public async Task AfterAConfigWrite_ProvablyReadOnlyCommandsStillRun(string command)
    {
        Directory.CreateDirectory(Root);
        var context = PermissionTestSupport.Context(EsCode.Domain.Enums.PermissionModes.Auto, written: ["package.json"], workspace: Root);
        var assessment = EsCode.Infrastructure.Guards.TerminalCommandGate.Assess(command, Root);
        Assert.Equal(CommandSafety.Safe, assessment.Level);

        Assert.False(await new TerminalPermissionPolicy(new AutoModeApprover(new ScriptedEvaluator()))
            .RequiresApprovalAsync(context, assessment, command, context.Settings, CancellationToken.None));
    }

    [Theory]
    [InlineData("app:package.json")]
    [InlineData("web\\package.json")]
    [InlineData("./PACKAGE.JSON")]
    [InlineData("package.json.")]
    [InlineData("package.json. .")]
    [InlineData("api:src\\Shop\\Shop.CSPROJ")]
    [InlineData("tools/.cargo/config.toml")]
    public void ConfigFiles_AreRecognisedInEveryWrittenForm(string path) => Assert.True(BuildConfigFiles.IsConfigFile(path));

    [Theory]
    [InlineData("jest.config.js::$DATA")]
    [InlineData("C:/ws/web/jest.config.js:hidden:$DATA")]
    [InlineData("C:\\ws\\web\\JEST~1.JS")]
    [InlineData("/ws/web/PACKAG~1")]
    [InlineData("vitest.config.ts.")]
    [InlineData("/ws/web/vitest.config.ts .")]
    [InlineData("/ws/web/notes.txt:payload")]
    [InlineData("/ws/tools/.cargo/config")]
    public void ConfigFiles_FailClosedOnStreamsShortNamesAndTrailingDots(string path) => Assert.True(BuildConfigFiles.IsConfigFile(path));

    [Theory]
    [InlineData("/ws/web/src/cart.js")]
    [InlineData("C:\\ws~old\\src\\cart.js")]
    [InlineData("/ws/jest.config.js.d/readme.md")]
    public void OnlyTheLastSegmentDecides(string path) => Assert.False(BuildConfigFiles.IsConfigFile(path));

    [Fact]
    public void CanonicalPathsAloneMakeCommandsAsk() =>
        Assert.Contains("yapılandırma", AutoCommandRules.AskReason(Clean, "echo hi > out.txt", [Root], [], [Path.Combine(Root, "jest.config.js")]));
}
