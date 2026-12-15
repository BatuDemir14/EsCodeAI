namespace EsCode.Application.Models;

/// <summary>A prompt that invoked a command: the command, what followed its name, and the text the model receives.</summary>
public sealed record SlashCommandInvocation(SlashCommand Command, string Arguments, string ExpandedText);
