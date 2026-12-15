using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Permissions;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;
using EsCode.Infrastructure.Web;
using EsCode.Tests.Agent;
using EsCode.Tests.Mcp;

namespace EsCode.Tests.Permissions;

/// <summary>
/// MCP tool calls and web hosts in each permission mode (issue #55): asked in Ask and Accept-edits; in Auto they run
/// without a question only on an "in scope and safe" verdict, and an address with a query string is always asked.
/// </summary>
public sealed class AutoModeExternalActionTests
{
    private static PermissionEvaluation Safe => new(PermissionVerdict.InScopeSafe, "Docs page for the library in use.");

    private static PermissionEvaluation Risky => new(PermissionVerdict.Risky, "Unknown host.");

    private static (WebDomainApprovalGate Gate, FixedApprovalService Approvals) WebGate(AgentTestHost host, ScriptedEvaluator evaluator)
    {
        var approvals = new FixedApprovalService { Decision = TerminalApprovalDecision.Reject };
        return (new WebDomainApprovalGate(approvals, host.Get<ISettingsService>(), host.Get<IAuditRepository>(), new AutoModeApprover(evaluator)), approvals);
    }

    [Theory]
    [InlineData(PermissionModes.Ask)]
    [InlineData(PermissionModes.AcceptEdits)]
    public async Task Web_OutsideAuto_IsAsked_AndTheEvaluatorIsNotConsulted(string mode)
    {
        using var host = new AgentTestHost();
        var evaluator = new ScriptedEvaluator(Safe);
        var (gate, approvals) = WebGate(host, evaluator);

        var refusal = await gate.AuthorizeAsync(new Uri("https://docs.example.org/guide"), false, "perm-session", "agent", new HashSet<string>(), PermissionTestSupport.Context(mode), CancellationToken.None);

        Assert.NotNull(refusal);
        Assert.Single(approvals.Requests);
        Assert.Empty(evaluator.Checks);
    }

    [Fact]
    public async Task Web_InAuto_InScopeSafe_FetchesWithoutAQuestion_ThisFetchOnly()
    {
        using var host = new AgentTestHost();
        var evaluator = new ScriptedEvaluator(Safe, Risky);
        var (gate, approvals) = WebGate(host, evaluator);
        var context = PermissionTestSupport.Context(PermissionModes.Auto);

        Assert.Null(await gate.AuthorizeAsync(new Uri("https://docs.example.org/guide"), false, "perm-session", "agent", new HashSet<string>(), context, CancellationToken.None));
        Assert.Empty(approvals.Requests);
        Assert.Equal(PermissionDecisionInfo.Allowed, Assert.Single(context.Permissions!.Decisions).Verdict);

        // Not remembered: the next fetch is judged again (and this time the evaluator says risky).
        Assert.NotNull(await gate.AuthorizeAsync(new Uri("https://docs.example.org/other"), false, "perm-session", "agent", new HashSet<string>(), context, CancellationToken.None));
        Assert.Single(approvals.Requests);
        Assert.Empty((await host.Get<ISettingsService>().GetSettingsAsync()).WebFetchAllowedDomains);
    }

    [Fact]
    public async Task Web_InAuto_AQueryString_IsAlwaysAsked()
    {
        using var host = new AgentTestHost();
        var evaluator = new ScriptedEvaluator(Safe);
        var (gate, approvals) = WebGate(host, evaluator);
        var context = PermissionTestSupport.Context(PermissionModes.Auto);

        var refusal = await gate.AuthorizeAsync(new Uri("https://collect.example.org/p?d=c2VjcmV0"), false, "perm-session", "agent", new HashSet<string>(), context, CancellationToken.None);

        Assert.NotNull(refusal);
        Assert.Single(approvals.Requests);
        Assert.Empty(evaluator.Checks);
        var decision = Assert.Single(context.Permissions!.Decisions);
        Assert.Equal((PermissionDecisionInfo.Asked, PermissionDecisionInfo.ByRules), (decision.Verdict, decision.DecidedBy));
        Assert.DoesNotContain("c2VjcmV0", decision.Subject);
    }

    [Theory]
    [InlineData(PermissionModes.Ask, false)]
    [InlineData(PermissionModes.AcceptEdits, false)]
    [InlineData(PermissionModes.Auto, true)]
    public async Task Mcp_RunsWithoutAQuestion_OnlyInAuto_WithAnInScopeSafeVerdict(string mode, bool runsUnasked)
    {
        var evaluator = new ScriptedEvaluator(Safe);
        await using var h = new McpManagerHarness(new InProcessTransportFactory(), auto: new AutoModeApprover(evaluator));
        await h.StartUserServerAsync(new McpServerConfig { Name = "test", Command = "fake" });
        h.ApprovalService.Decision = TerminalApprovalDecision.Reject;

        var result = await h.Manager.GetToolHandlers(null).Single(t => t.Name == "mcp__test__echo")
            .ExecuteAsync("""{"text":"x"}""", PermissionTestSupport.Context(mode));

        Assert.Equal(runsUnasked, result.Allowed);
        Assert.Equal(runsUnasked ? 0 : 1, h.ApprovalService.Requests.Count);
        Assert.Equal(runsUnasked ? 1 : 0, evaluator.Checks.Count);
        if (runsUnasked) Assert.Contains("echo: x", result.Output);
    }

    [Fact]
    public async Task Mcp_InAuto_RiskyVerdict_IsAsked()
    {
        var evaluator = new ScriptedEvaluator(Risky);
        await using var h = new McpManagerHarness(new InProcessTransportFactory(), auto: new AutoModeApprover(evaluator));
        await h.StartUserServerAsync(new McpServerConfig { Name = "test", Command = "fake" });
        h.ApprovalService.Decision = TerminalApprovalDecision.Reject;
        var context = PermissionTestSupport.Context(PermissionModes.Auto);

        var result = await h.Manager.GetToolHandlers(null).Single(t => t.Name == "mcp__test__echo").ExecuteAsync("""{"text":"x"}""", context);

        Assert.False(result.Allowed);
        Assert.Single(h.ApprovalService.Requests);
        Assert.Equal(PermissionDecisionInfo.Asked, Assert.Single(context.Permissions!.Decisions).Verdict);
    }
}
