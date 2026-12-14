namespace EsCode.Benchmarks.Running;

public enum BenchmarkMode
{
    /// <summary>A scripted model replays prepared steps. Validates the runner; runs on CI.</summary>
    Scripted = 0,

    /// <summary>The user's own provider and model. Started by the user only.</summary>
    Live = 1
}
