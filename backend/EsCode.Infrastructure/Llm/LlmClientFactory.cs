using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Llm;

public sealed class LlmClientFactory : ILlmClientFactory
{
    private readonly IEnumerable<ILlmClient> _clients;

    public LlmClientFactory(IEnumerable<ILlmClient> clients)
    {
        _clients = clients;
    }

    public ILlmClient CreateClient(LlmProviderKind kind)
    {
        return _clients.FirstOrDefault(c => c.SupportedKind == kind)
               ?? throw new NotSupportedException($"No ILlmClient registered for provider kind '{kind}'.");
    }
}
