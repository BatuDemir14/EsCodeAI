using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services;
using EsCode.Application.Services.Guards;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Infrastructure.Guards;

/// <summary>
/// The terminal side of issue #52, used by <c>run_terminal</c> and the verification runner. A command is assessed by
/// <see cref="CommandGuard"/> against the real working directory:
/// <list type="bullet">
/// <item><see cref="CommandSafety.Forbidden"/> (destructive database commands): refused with a soft-delete hint, never
/// asked — unless <c>AllowDestructiveSql</c> is on, then treated as destructive;</item>
/// <item><see cref="CommandSafety.Destructive"/>: refused in read-only modes, otherwise always asked (approval kind
/// <c>delete</c>, one-time only: a session or "always" answer never covers it), whatever the terminal policy;</item>
/// <item>anything else goes through the normal approval (<see cref="ITerminalApprovalService.RequiresApproval"/>), which
/// asks for everything not provably safe; database writes show their details there.</item>
/// </list>
/// Hooks cannot approve any of this: they only see the call before this gate runs, and can only block it.
/// </summary>
public sealed class TerminalCommandGate
{
    public const string SoftDeleteHint =
        "For deletions use a soft delete instead, e.g. UPDATE <table> SET isDeleted = 1 WHERE id = <id>; for schema changes ask the user to run them.";

    private readonly ITerminalApprovalService _approvals;
    private readonly IModePolicyService _modes;

    public TerminalCommandGate(ITerminalApprovalService approvals, IModePolicyService modes)
    {
        _approvals = approvals;
        _modes = modes;
    }

    /// <summary>The outcome of <see cref="AuthorizeAsync"/>.</summary>
    /// <param name="Refusal">Set when the command must not run: the tool result for the model.</param>
    /// <param name="Approved">True when the user already approved it here (the normal approval is then skipped).</param>
    public sealed record Decision(CommandAssessment Assessment, string? Refusal, bool Approved);

    public static CommandAssessment Assess(string command, string workingDirectory) =>
        CommandGuard.Assess(command, ProbeFor(workingDirectory), TerminalApprovalService.CurrentDialect);

    public async Task<Decision> AuthorizeAsync(ToolExecutionContext context, string command, string workingDirectory, AppSettings settings, CancellationToken ct)
    {
        var assessment = Assess(command, workingDirectory);
        var level = assessment.Level;
        if (level == CommandSafety.Forbidden && settings.AllowDestructiveSql) level = CommandSafety.Destructive;

        if (level == CommandSafety.Forbidden)
        {
            RecordInAuto(context, command, PermissionDecisionInfo.Refused, "Veritabanı güvenlik kuralı: yıkıcı veritabanı komutları hiçbir kipte çalıştırılmaz.");
            var statements = string.Join("; ", assessment.Hits.Where(h => h.Rule == "sql-forbidden").SelectMany(h => h.Details).Take(5));
            return new Decision(assessment,
                $"Refused by the database safety rule: destructive database commands (DELETE, DROP, TRUNCATE, ALTER, RENAME, GRANT/REVOKE, " +
                $"dropdb, Mongo delete*/drop*/remove, Redis DEL/FLUSH*, migration drop/reset/rollback) are never run by the agent. Found: {statements}. " +
                SoftDeleteHint + " Do not retry this command.",
                false);
        }

        if (level != CommandSafety.Destructive) return new Decision(assessment, null, false);

        if (!_modes.IsPermissionGranted(context.ActiveMode, ToolPermissionFlags.RunMutatingTerminal, context.Settings))
        {
            RecordInAuto(context, command, PermissionDecisionInfo.Refused, $"Salt okunur kipte silen/taşıyan/üzerine yazan komut reddedildi ({assessment.RuleCodes}).");
            return new Decision(assessment,
                $"Mode '{context.ActiveMode.Name}' is read-only; the command '{command}' deletes, moves or overwrites data ({assessment.RuleCodes}) and was refused.",
                false);
        }

        RecordInAuto(context, command, PermissionDecisionInfo.Asked, $"Silen, taşıyan ya da üzerine yazan komut ({assessment.RuleCodes}); her kipte her seferinde sorulur.");
        var guard = new ApprovalGuardInfo(assessment.Hits, [], null, assessment.Warning);
        var decision = await _approvals.RequestGuardedApprovalAsync(
            context.SessionId,
            PendingTerminalApprovalDto.KindDelete,
            command,
            workingDirectory,
            "Agent dosya/veri silen, taşıyan ya da üzerine yazan bir komut çalıştırmak istiyor; her seferinde onayınız gerekir.",
            guard,
            ct);

        return decision == TerminalApprovalDecision.Reject
            ? new Decision(assessment,
                $"User declined the destructive command '{command}' ({assessment.RuleCodes}). Nothing was run. Do NOT retry it or a variant of it; " +
                "continue without deleting or overwriting, or explain to the user why it is needed.",
                false)
            : new Decision(assessment, null, true);
    }

    /// <summary>Auto mode shows every decision in the turn trace (issue #55); these are the guards' hard floor.</summary>
    private static void RecordInAuto(ToolExecutionContext context, string command, string verdict, string reason)
    {
        if (context.Permissions is { IsAuto: true } scope)
        {
            scope.Record("terminal", command, verdict, PermissionDecisionInfo.ByRules, reason);
        }
    }

    /// <summary>Looks at paths relative to the working directory; reads small files inside the workspace only.</summary>
    private static PathProbe ProbeFor(string workingDirectory)
    {
        string Full(string p) => Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(workingDirectory, p));
        return new PathProbe(
            p => SafeIo(() => RealPath.Exists(Full(p)), true),
            p => SafeIo(() => Directory.Exists(Full(p)), false),
            p => SafeIo(() => ReadInside(workingDirectory, Full(p)), null),
            p => SafeIo(() => RealPath.RelativeToRoot(workingDirectory, Full(p)) is not null && RealPath.Exists(Full(p)), false));
    }

    private static string? ReadInside(string workingDirectory, string full)
    {
        var real = RealPath.Resolve(full);
        var root = RealPath.Resolve(workingDirectory);
        if (real is null || root is null || !File.Exists(real)) return null;
        var relative = Path.GetRelativePath(root, real);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return null;
        return new FileInfo(real).Length <= 512 * 1024 ? File.ReadAllText(real) : null;
    }

    private static T SafeIo<T>(Func<T> action, T fallback)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return fallback;
        }
    }
}
