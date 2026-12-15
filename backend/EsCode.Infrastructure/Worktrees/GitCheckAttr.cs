using System.Text;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// Asks Git itself which attributes apply (<c>git check-attr -a -z --stdin</c>), for the files in a worktree or, with
/// <c>--source</c> (Git 2.40 or later), in a commit. A path that gets a <c>filter</c>, a named <c>diff</c> or
/// <c>merge</c> driver (other than Git's built-ins), <c>working-tree-encoding</c> or <c>ident</c> is refused unless the
/// user's configuration defines that driver or the base commit already gave the path the same value. The
/// <c>.gitattributes</c> parser runs as well, as a second layer.
/// </summary>
public sealed class GitCheckAttr
{
    private static readonly HashSet<string> Watched = new(StringComparer.Ordinal) { "filter", "diff", "merge", "working-tree-encoding", "ident" };
    private static readonly HashSet<string> NoDriver = new(StringComparer.Ordinal) { "unspecified", "unset", "set" };
    private static readonly HashSet<string> BuiltInMerge = new(StringComparer.Ordinal) { "text", "binary", "union" };

    private readonly WorktreeGitRunner _git;

    public GitCheckAttr(WorktreeGitRunner git)
    {
        _git = git;
    }

    /// <summary>Null when every path is safe; otherwise the first problem, naming the path and attribute.</summary>
    public async Task<string?> FindProblemAsync(
        string cwd,
        IReadOnlyDictionary<string, string>? env,
        IReadOnlyList<string> paths,
        string? source,
        string baseCommit,
        IReadOnlySet<string> configurationKeys,
        CancellationToken ct)
    {
        if (paths.Count == 0) return null;
        await EnsureSourceSupportedAsync(cwd, ct);
        var current = await QueryAsync(cwd, env, paths, source, ct);
        var suspicious = current.Where(a => !IsAllowed(a.Attribute, a.Value, configurationKeys)).ToList();
        if (suspicious.Count == 0) return null;

        var atBase = await QueryAsync(cwd, env, suspicious.Select(a => a.Path).Distinct(StringComparer.Ordinal).ToList(), baseCommit, ct);
        var known = atBase.Select(a => (a.Path, a.Attribute, a.Value)).ToHashSet();
        var problem = suspicious.FirstOrDefault(a => !known.Contains((a.Path, a.Attribute, a.Value)));
        return problem.Path is null
            ? null
            : $"{problem.Path} dosyasına '{problem.Attribute}={problem.Value}' özniteliği uygulanıyor; bu sürücü sizin Git yapılandırmanızda " +
              "tanımlı değil. Güvenlik için işin değişiklikleri commit edilmedi ve uygulanamaz.";
    }

    private static bool IsAllowed(string attribute, string value, IReadOnlySet<string> keys) => attribute switch
    {
        "working-tree-encoding" => value is "unspecified" or "unset",
        "ident" => value is "unspecified" or "unset",
        "filter" => NoDriver.Contains(value) || keys.Any(k => k.StartsWith($"filter.{value}.", StringComparison.Ordinal)),
        "diff" => NoDriver.Contains(value) || GitAttributesGuard.IsBuiltInDiffDriver(value) || keys.Any(k => k.StartsWith($"diff.{value}.", StringComparison.Ordinal)),
        "merge" => NoDriver.Contains(value) || BuiltInMerge.Contains(value) || keys.Any(k => k.StartsWith($"merge.{value}.", StringComparison.Ordinal)),
        _ => true
    };

    private async Task<List<(string Path, string Attribute, string Value)>> QueryAsync(
        string cwd, IReadOnlyDictionary<string, string>? env, IReadOnlyList<string> paths, string? source, CancellationToken ct)
    {
        string[] args = source is null
            ? ["check-attr", "-a", "-z", "--stdin"]
            : ["check-attr", "--source=" + source, "-a", "-z", "--stdin"];
        var input = Encoding.UTF8.GetBytes(string.Join('\0', paths) + "\0");
        var result = await _git.RunAsync(cwd, args, null, env, null, input, ct);
        if (!result.Succeeded)
        {
            throw new WorktreeSafetyException("Git öznitelikleri denetlenemedi: " + result.StandardError.Trim(), tampered: false);
        }
        var fields = result.Text.Split('\0');
        var list = new List<(string, string, string)>();
        for (int i = 0; i + 2 < fields.Length; i += 3)
        {
            if (Watched.Contains(fields[i + 1])) list.Add((fields[i], fields[i + 1], fields[i + 2]));
        }
        return list;
    }

    private async Task EnsureSourceSupportedAsync(string cwd, CancellationToken ct)
    {
        var version = await _git.RunAsync(cwd, ["version"], ct);
        var text = version.Trimmed.Replace("git version ", string.Empty, StringComparison.Ordinal);
        var parts = text.Split('.', ' ');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor) ||
            major < 2 || (major == 2 && minor < 40))
        {
            throw new WorktreeSafetyException("Arka plan işlerinin güvenlik denetimi Git 2.40 veya üstünü gerektirir.", tampered: false);
        }
    }
}
