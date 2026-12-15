using System.Text;
using EsCode.Application.Models;

namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// The messages of a graph question: a system prompt that asks for one JSON object (summary, what it does,
/// connections with file:line, main flow, referenced files by handle), earlier questions of the panel, and the
/// grounded context with the question. Small local models often ignore the format; the parser copes with that.
/// </summary>
public static class CodeGraphAskPrompt
{
    private const string TurkishLetters = "çğıöşüÇĞİÖŞÜ";

    private static readonly string[] TurkishWords =
        ["ne", "nedir", "nereye", "nerede", "nasıl", "nasil", "neden", "hangi", "kim", "bu", "mi", "mı", "mu", "mü",
         "yapıyor", "yapiyor", "bağlı", "bagli", "kullanıyor", "kullaniyor", "servis", "dosya", "ve", "ile", "için", "icin"];

    /// <summary>True when the question reads as Turkish (its letters, or two or more common Turkish words).</summary>
    public static bool IsTurkish(string question)
    {
        if (question.Any(c => TurkishLetters.Contains(c))) return true;
        var words = question.ToLowerInvariant().Split([' ', '?', ',', '.', '!', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return words.Count(w => TurkishWords.Contains(w)) >= 2;
    }

    /// <summary>The follow-up message that asks a model to go on with an answer cut off at the output limit.</summary>
    public const string ContinueInstruction =
        "Yanıtın uzunluk sınırında kesildi. Kaldığın yerden, son karakterden itibaren devam et; baştan başlama, tekrar etme.";

    public static string SystemPrompt(bool turkish)
    {
        var language = turkish ? "Turkish" : "the language of the question";
        return $$"""
OUTPUT FORMAT FIRST: your whole reply is ONE JSON object. It starts with "{" and ends with "}". No markdown, no
headings, no code fences, no text before or after it. The schema is below.

You are EsCode's code graph explainer. Explain what a piece of code does and what it is connected to, using ONLY
the files, edges and source snippets given below. Never invent files or line numbers; if something is not in the
context, say that it is not visible in the graph.

Files have short handles (N1, N2, …). An edge "N3 -> N1 calls X @ path:12" means N3 uses N1 at path line 12.

Answer in {{language}} with ONE JSON object and nothing else (no markdown, no text before or after):
{
  "summary": "2-3 plain sentences: what it is and its role",
  "whatItDoes": ["short bullet", "short bullet"],
  "connections": [
    {"relation": "caller|callee|dependency|consumer", "node": "N2", "file": "path/of/file", "line": 12, "note": "why they are linked"}
  ],
  "flow": ["N3", "N1", "N2"],
  "nodes": ["N1", "N2", "N3"]
}
- caller/consumer: uses the focus; callee/dependency: used by the focus.
- "flow" is the main call chain in order (who calls whom), at most 6 handles.
- "nodes" lists every handle your answer talks about.
- Keep it short: at most 6 bullets and 10 connections, each string one sentence.
- Only if you truly cannot write JSON, answer in short markdown instead (a summary, then bullet lists).
""";
    }

    public static List<LlmChatMessage> Build(
        string question,
        CodeGraphAskContext context,
        string? focusNodeId,
        IReadOnlyList<CodeGraphAskTurn>? history)
    {
        bool turkish = IsTurkish(question);
        var messages = new List<LlmChatMessage> { new("system", SystemPrompt(turkish)) };

        foreach (var turn in (history ?? []).TakeLast(CodeGraphAskLimits.MaxHistoryTurns))
        {
            if (string.IsNullOrWhiteSpace(turn.Question)) continue;
            messages.Add(new LlmChatMessage("user", Cap(turn.Question, CodeGraphAskLimits.MaxHistoryChars)));
            messages.Add(new LlmChatMessage("assistant", Cap(turn.Answer ?? string.Empty, CodeGraphAskLimits.MaxHistoryChars)));
        }

        var user = new StringBuilder();
        user.AppendLine("KOD GRAFİĞİ BAĞLAMI");
        user.AppendLine(context.Text);
        user.AppendLine();
        var focus = FocusLine(context, focusNodeId);
        if (focus is not null) user.AppendLine(focus);
        user.Append("Soru: ").AppendLine(Cap(question, CodeGraphAskLimits.MaxQuestionChars));
        user.Append("Yalnızca JSON nesnesiyle yanıt ver.");
        messages.Add(new LlmChatMessage("user", user.ToString()));
        return messages;
    }

    private static string? FocusLine(CodeGraphAskContext context, string? focusNodeId)
    {
        if (string.IsNullOrWhiteSpace(focusNodeId)) return null;
        var handle = context.Handles.FirstOrDefault(h => string.Equals(h.Value, focusNodeId, StringComparison.Ordinal)).Key;
        return handle is null ? null : $"Odak (seçili dosya): {handle} = {focusNodeId}";
    }

    private static string Cap(string text, int max) => text.Length <= max ? text.Trim() : text[..max].Trim() + "…";
}
