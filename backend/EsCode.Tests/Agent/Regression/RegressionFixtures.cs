namespace EsCode.Tests.Agent.Regression;

/// <summary>Shared inputs of the agent-loop regression tests.</summary>
public static class RegressionFixtures
{
    /// <summary>A plan long enough (over 100 characters) for Plan mode to save it as a plan file.</summary>
    public const string PlanText =
        "# Plan\n\n## Goal\nShip the feature in small steps.\n\n## Tasks\n- [ ] Create `src/app.ts`\n- [ ] Create `src/app.test.ts`\n\n## Verification\n- `npm test`\n";

    /// <summary>Creates <c>src/file0.txt</c> .. <c>src/file{count-1}.txt</c> in the workspace of the host.</summary>
    public static void SeedFiles(AgentTestHost host, int count)
    {
        for (int i = 0; i < count; i++)
        {
            host.WriteFile($"src/file{i}.txt", $"content {i}");
        }
    }

    public static string[] PlanFiles(AgentTestHost host)
    {
        var plans = Path.Combine(host.Workspace, "plans");
        return Directory.Exists(plans) ? Directory.GetFiles(plans, "*.md") : [];
    }
}
