using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Tests.Agent.Regression;

/// <summary>The modes the regression matrix runs in: the built-in ones and two custom modes.</summary>
public static class RegressionModes
{
    /// <summary>Custom mode that may only read and search.</summary>
    public const string CustomReader = "custom-reader";

    /// <summary>Custom mode that may also write files and run terminal commands.</summary>
    public const string CustomBuilder = "custom-builder";

    public static readonly string[] All = ["ask", "plan", "agent", "debug", CustomReader, CustomBuilder];
    public static readonly string[] ReadOnly = ["ask", "plan", CustomReader];
    public static readonly string[] WriteCapable = ["agent", "debug", CustomBuilder];

    public static TheoryData<string> AllData => new(All);
    public static TheoryData<string> ReadOnlyData => new(ReadOnly);
    public static TheoryData<string> WriteCapableData => new(WriteCapable);

    public static bool CanWrite(string modeId) => WriteCapable.Contains(modeId);

    public static async Task RegisterCustomModesAsync(AgentTestHost host)
    {
        var modes = host.Get<IModePolicyService>();
        await modes.SaveCustomModeAsync(new ModeProfile
        {
            Id = CustomReader,
            Name = "Reader",
            Description = "Custom read-only reviewer",
            Permissions = ToolPermissionFlags.ReadFiles | ToolPermissionFlags.SearchCode,
            SystemPrompt = "You are a careful code reviewer. You may only read."
        });
        await modes.SaveCustomModeAsync(new ModeProfile
        {
            Id = CustomBuilder,
            Name = "Builder",
            Description = "Custom mode that edits files and runs commands",
            Permissions = ToolPermissionFlags.ReadFiles
                          | ToolPermissionFlags.SearchCode
                          | ToolPermissionFlags.WriteFiles
                          | ToolPermissionFlags.RunReadOnlyTerminal
                          | ToolPermissionFlags.RunMutatingTerminal,
            SystemPrompt = "You are a builder. Edit files directly."
        });
    }
}
