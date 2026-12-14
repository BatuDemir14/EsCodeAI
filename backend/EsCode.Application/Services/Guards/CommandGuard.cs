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

        var strict = StrictSafeCommands.Check(commandLine, dialect, paths);
        if (hits.Count == 0 && strict == StrictSafeCommands.Kind.Safe) return new CommandAssessment(CommandSafety.Safe, hits, null);
        if (hits.Count == 0 && strict == StrictSafeCommands.Kind.EntryPoint) return new CommandAssessment(CommandSafety.EntryPoint, hits, null);
        return new CommandAssessment(CommandSafety.NeedsApproval, hits, warning);
    }

    /// <summary>
    /// Whether the normal approval must be asked for an assessed command. Findings always win: a user allowlist prefix
    /// or a policy can only relax a command the classifier reported nothing about.
    /// </summary>
    public static bool RequiresApproval(CommandAssessment assessment, string commandLine, Domain.Entities.AppSettings settings)
    {
        if (assessment.Level == CommandSafety.Safe) return false;
        if (assessment.Hits.Count > 0 || assessment.Level is CommandSafety.Destructive or CommandSafety.Forbidden) return true;

        // A prefix the user allowlisted vouches for one simple command only ("npm install; rm -rf x" does not ride along).
        var trimmed = commandLine.Trim();
        if (settings.CommandAllowlist is { Count: > 0 } &&
            ShellCommandSafety.IsSingleSimpleCommandForUserAllowlist(trimmed) &&
            settings.CommandAllowlist.Any(prefix => !string.IsNullOrWhiteSpace(prefix) && trimmed.StartsWith(prefix.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var policy = (settings.TerminalApprovalPolicy ?? "ask").Trim().ToLowerInvariant();
        return !(assessment.Level == CommandSafety.EntryPoint && policy is "auto_build" or "auto_all");
    }
}
