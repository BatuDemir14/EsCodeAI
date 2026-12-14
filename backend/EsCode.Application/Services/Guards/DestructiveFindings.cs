using EsCode.Application.Models;

namespace EsCode.Application.Services.Guards;

/// <summary>Collects the rules a command line triggers while <see cref="DestructiveCommandClassifier"/> walks it.</summary>
internal sealed class DestructiveFindings
{
    public const string Delete = "terminal-delete";
    public const string Overwrite = "terminal-overwrite";
    public const string Move = "terminal-move";
    public const string GitDiscard = "terminal-git-discard";
    public const string Unsure = "terminal-unsure";

    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        [Delete] = "Dosya veya klasör silen komut",
        [Overwrite] = "Var olan bir dosyanın üzerine yazan ya da içeriğini silen komut veya yönlendirme (>)",
        [Move] = "Dosyaları var olan bir hedefin üzerine taşıyan veya kopyalayan komut",
        [GitDiscard] = "Git'teki kaydedilmemiş değişiklikleri ya da izlenmeyen dosyaları silen komut",
        [Unsure] = "Komut güvenle çözümlenemedi; dosya silebileceği varsayıldı"
    };

    private readonly Dictionary<string, List<string>> _details = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();

    public bool Recursive { get; private set; }

    public bool Any => _order.Count > 0;

    public void Add(string rule, string detail, bool recursive = false)
    {
        if (!_details.TryGetValue(rule, out var list))
        {
            list = new List<string>();
            _details[rule] = list;
            _order.Add(rule);
        }
        if (!list.Contains(detail, StringComparer.Ordinal) && list.Count < 10) list.Add(detail);
        Recursive |= recursive;
    }

    public DestructiveCommandVerdict? ToVerdict() =>
        Any
            ? new DestructiveCommandVerdict(_order.Select(r => new GuardRuleHit(r, Texts[r], _details[r])).ToList(), Recursive)
            : null;
}
