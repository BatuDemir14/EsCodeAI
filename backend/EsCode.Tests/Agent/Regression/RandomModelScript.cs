using EsCode.Application.Models;

namespace EsCode.Tests.Agent.Regression;

/// <summary>
/// A deterministic "random" model: what it answers to call <c>n</c> depends only on the seed and <c>n</c>.
/// It mixes everything a misbehaving model does: endless tool calls, repeats, calls that fail or are denied,
/// broken arguments, text-protocol calls, empty and reasoning-only answers, provider errors. The seed also
/// picks a temperament (<see cref="Profile"/>) so that every limit is reached by some seeds.
/// </summary>
public sealed class RandomModelScript
{
    private static readonly string[] Paths = ["src/file0.txt", "src/file1.txt", "src/file2.txt", "src/missing.txt", "src", "."];
    private static readonly string[] Contents = ["alpha", "beta", "gamma"];

    private readonly int _seed;
    private readonly FuncLlm _llm;

    public RandomModelScript(int seed)
    {
        _seed = seed;
        _llm = new FuncLlm(Respond);
    }

    public FuncLlm Llm => _llm;

    /// <summary>
    /// 0 chaotic (anything goes), 1 explorer (a new successful read every round, never an answer),
    /// 2 burst (several new calls per round), 3 forbidden (a denied write next to a new read every round).
    /// Rounds with several calls are kept rare and small: the tools then run in parallel and their audit
    /// writes contend for the test database, which costs time without testing anything more.
    /// </summary>
    public int Profile => (_seed % 8) switch
    {
        0 or 1 or 2 => 0,
        3 or 4 => 1,
        5 => 2,
        _ => 3
    };

    /// <summary>How likely the chaotic model is to simply answer; low values make long, stubborn turns.</summary>
    public int AnswerPercent => 4 + (_seed / 8 % 5 * 6);

    private IReadOnlyList<LlmStreamChunk> Respond(int call, LlmCompletionRequest request)
    {
        var random = new Random(unchecked((_seed * 7919) + (call * 104729)));
        int roll = random.Next(100);

        if (request.Tools is null)
        {
            // Closing / summary calls: usually text, sometimes nothing, sometimes a failure.
            if (roll < 70) return FuncLlm.Text(RegressionFixtures.PlanText);
            if (roll < 85) return [];
            if (roll < 93) return FuncLlm.Text("<tool_call>{\"name\": \"read_file\", \"arguments\": {\"path\": \"src/file0.txt\"}}</tool_call>");
            throw new HttpRequestException("LLM API Error (503): overloaded");
        }

        switch (Profile)
        {
            case 1:
                return _llm.Calls(NewRead(call, 0));
            case 2:
                return _llm.Calls(Enumerable.Range(0, 2).Select(n => NewRead(call, n)).ToArray());
            case 3:
                return _llm.Calls(
                    ("write_file", $"{{\"path\":\"plans/own-plan-{call}.md\",\"content\":\"plan {call}\"}}"),
                    NewRead(call, 0));
        }

        if (roll < AnswerPercent) return FuncLlm.Text(RegressionFixtures.PlanText);
        if (roll < AnswerPercent + 3) return [];
        if (roll < AnswerPercent + 5) return [new LlmStreamChunk(ContentDelta: " \n ")];
        if (roll < AnswerPercent + 7) return [new LlmStreamChunk(ReasoningDelta: "thinking without answering")];
        if (roll < AnswerPercent + 9) throw new HttpRequestException("LLM API Error (500): upstream failure");
        if (roll < AnswerPercent + 12) return FuncLlm.Text("Shall I continue with the remaining tasks?");
        if (roll < AnswerPercent + 15) return FuncLlm.Text("```ts\nexport const a = 1;\nexport const b = 2;\nexport const c = 3;\nexport const d = 4;\nexport const e = 5;\n```");
        if (roll < AnswerPercent + 20)
        {
            return FuncLlm.Text($"<tool_call>{{\"name\": \"read_file\", \"arguments\": {{\"path\": \"{Pick(random, Paths)}\"}}}}</tool_call>");
        }

        int count = random.Next(100) < 88 ? 1 : random.Next(2, 4);
        return _llm.Calls(Enumerable.Range(0, count).Select(_ => RandomCall(random, call)).ToArray());
    }

    private static (string Name, string ArgsJson) RandomCall(Random random, int call)
    {
        string path = Pick(random, Paths);
        return random.Next(12) switch
        {
            0 or 1 or 2 => ("read_file", $"{{\"path\":\"{path}\"}}"),
            3 => ("read_file", $"{{ \"startLine\": 1, \"path\": \"{path}\" }}"),
            4 => ("list_directory", $"{{\"path\":\"{path}\"}}"),
            5 => ("search_code", $"{{\"query\":\"content {random.Next(4)}\"}}"),
            6 or 7 => ("write_file", $"{{\"path\":\"out/gen{random.Next(3)}.txt\",\"content\":\"{Pick(random, Contents)}\"}}"),
            8 => ("write_file", $"{{\"path\":\"plans/own-plan.md\",\"content\":\"plan {call}\"}}"),
            9 => ("delete_everything", "{}"),
            10 => ("read_file", "{\"path\": "),
            _ => ("read_file", $"{{\"path\":\"src/file{call % 3}.txt\"}}")
        };
    }

    /// <summary>A read that succeeds and was never asked before in this turn.</summary>
    private static (string Name, string ArgsJson) NewRead(int call, int n) =>
        ("read_file", $"{{\"path\":\"src/file{(call + n) % 3}.txt\",\"startLine\":1,\"endLine\":{(call * 20) + n + 1}}}");

    private static string Pick(Random random, string[] values) => values[random.Next(values.Length)];
}
