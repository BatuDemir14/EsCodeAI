using EsCode.Application.Models.Observability;
using EsCode.Application.Services.Observability;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Security;

/// <summary>The turn trace (#59) names the issue #52 guard that refused a tool call.</summary>
public sealed class GuardDecisionClassifierTests
{
    [Theory]
    [InlineData("Refused: 'package.json' already exists. write_file and batch_write_files only create NEW files and never overwrite", ToolDecisionSources.ExistingFile)]
    [InlineData("Refused: the change to 'package.json' touches protected content (manifest-change: …)", ToolDecisionSources.EditScope)]
    [InlineData("Refused: '.git/config' is inside git internals (a .git folder or a git directory layout)", ToolDecisionSources.GitInternals)]
    [InlineData("User declined the destructive command 'rm -rf src' (terminal-delete).", ToolDecisionSources.DestructiveCommand)]
    [InlineData("Mode 'Plan' is read-only; the command 'rm -rf src' deletes, moves or overwrites data (terminal-delete) and was refused.", ToolDecisionSources.DestructiveCommand)]
    [InlineData("Refused by the database safety rule: destructive database commands …", ToolDecisionSources.DatabaseForbidden)]
    public void GuardRefusals_AreNamed(string result, string source) =>
        Assert.Equal(source, ToolDecisionClassifier.DecidedBy(new ToolExecutionRecord { Allowed = false, ResultContent = result }));
}
