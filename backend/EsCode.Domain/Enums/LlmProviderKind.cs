namespace EsCode.Domain.Enums;

public enum LlmProviderKind
{
    OpenAiCompatible = 0, // LM Studio, OpenAI, vLLM, Ollama (/v1), OpenRouter, DeepSeek, Gemini OpenAI
    Anthropic = 1,        // Claude API (/v1/messages)
    LcwGpt = 2            // LCW GPT corporate gateway (/api/service/message)
}
