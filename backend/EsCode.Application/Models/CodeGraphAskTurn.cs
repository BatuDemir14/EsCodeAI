namespace EsCode.Application.Models;

/// <summary>An earlier question of the same "ask the graph" panel and the summary that answered it (follow-ups).</summary>
public sealed record CodeGraphAskTurn(string Question, string Answer);
