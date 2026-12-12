namespace EsCode.Domain.Enums;

public enum AgentModeType
{
    Agent = 0,
    Plan = 1,
    Debug = 2,
    Multitask = 3,
    Ask = 4,
    Custom = 5
}

public enum LlmProviderKind
{
    OpenAiCompatible = 0, // LM Studio, OpenAI, vLLM, Ollama (/v1), OpenRouter, DeepSeek, Gemini OpenAI
    Anthropic = 1         // Claude API (/v1/messages)
}

public enum DiffReviewStatus
{
    Pending = 0,
    Accepted = 1,
    Rejected = 2,
    Conflict = 3
}

public enum AgentTaskStatus
{
    Pending = 0,
    Running = 1,
    WaitingForApproval = 2,
    Paused = 3,
    Completed = 4,
    Failed = 5,
    Cancelled = 6
}

[Flags]
public enum ToolPermissionFlags
{
    None = 0,
    ReadFiles = 1 << 0,
    SearchCode = 1 << 1,
    WriteFiles = 1 << 2,
    RunReadOnlyTerminal = 1 << 3,
    RunMutatingTerminal = 1 << 4,
    GitRead = 1 << 5,
    GitWrite = 1 << 6,
    SpawnSubAgents = 1 << 7,
    All = ReadFiles | SearchCode | WriteFiles | RunReadOnlyTerminal | RunMutatingTerminal | GitRead | GitWrite | SpawnSubAgents
}
