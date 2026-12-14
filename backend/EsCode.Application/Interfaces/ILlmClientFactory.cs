using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ILlmClientFactory
{
    ILlmClient CreateClient(LlmProviderKind kind);
}
