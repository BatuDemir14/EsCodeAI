namespace EsCode.Application.Models;

/// <summary>
/// The model's answer, parsed leniently. <paramref name="Structured"/> is false when the model did not return
/// usable JSON: then <paramref name="Summary"/> is its plain text and the lists hold only the files it
/// mentioned. <paramref name="Flow"/> is the main call chain as node ids; <paramref name="NodeIds"/> every
/// graph file the answer refers to (what the view highlights). <paramref name="RawText"/> is the model's text,
/// capped.
/// </summary>
public sealed record CodeGraphAnswer(
    bool Structured,
    string Summary,
    IReadOnlyList<string> WhatItDoes,
    IReadOnlyList<CodeGraphAnswerLink> Connections,
    IReadOnlyList<string> Flow,
    IReadOnlyList<string> NodeIds,
    string RawText);
