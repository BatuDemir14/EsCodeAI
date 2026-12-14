namespace EsCode.Application.Services.Guards;

/// <summary>
/// Decides how a terminal command line is handled (issue #52). It cannot fail open: a command skips the prompt only
/// when <see cref="StrictSafeCommands"/> proves it harmless (or it is an exact build/test entry point) AND the
/// destructive-command recognition (<see cref="DestructiveCommandClassifier"/>) found nothing. Recognition only ever
/// makes a command stricter: a recognised deletion is <see cref="CommandSafety.Destructive"/>, a destructive database
/// statement under any plausible reading is <see cref="CommandSafety.Forbidden"/>, and everything else that is not
/// provably safe is <see cref="CommandSafety.NeedsApproval"/>.
/// </summary>
public static class CommandGuard
{
    private static readonly HashSet<string> DestructiveRules = new(StringComparer.Ordinal)
    {
        "terminal-delete", "terminal-overwrite", "terminal-move", "terminal-git-discard", "sql-unbounded-write"
    };

    public static CommandAssessment Assess(string? commandLine, PathProbe? paths, ShellDialect dialect)
    {
        var verdict = DestructiveCommandClassifier.Classify(commandLine, paths, dialect);
        var hits = verdict?.Hits ?? [];
        var warning = verdict?.Warning;

        if (hits.Any(h => h.Rule == "sql-forbidden")) return new CommandAssessment(CommandSafety.Forbidden, hits, warning);
        if (hits.Any(h => DestructiveRules.Contains(h.Rule))) return new CommandAssessment(CommandSafety.Destructive, hits, warning);

        var strict = StrictSafeCommands.Check(commandLine, dialect);
        if (hits.Count == 0 && strict == StrictSafeCommands.Kind.Safe) return new CommandAssessment(CommandSafety.Safe, hits, null);
        if (hits.Count == 0 && strict == StrictSafeCommands.Kind.EntryPoint) return new CommandAssessment(CommandSafety.EntryPoint, hits, null);
        return new CommandAssessment(CommandSafety.NeedsApproval, hits, warning);
    }
}
