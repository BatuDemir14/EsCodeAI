using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Tests.Agent;

namespace EsCode.Tests.Models;

/// <summary>Stored providers get documented limits on read and save, without losing what the user typed.</summary>
public sealed class StoredModelLimitsTests : IDisposable
{
    private readonly AgentTestHost _host = new();

    [Fact]
    public async Task StoredGeminiModel_WithTheOldDefault_IsReadWithTheDocumentedWindow_UserValueIsKept()
    {
        var settings = _host.Get<ISettingsService>();
        await settings.SaveProviderAsync(new LlmProviderConfig
        {
            Id = "gemini",
            Name = "Gemini",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai",
            DefaultModel = "gemini-3.6-flash",
            Models =
            {
                new LlmModelInfo { Id = "gemini-3.6-flash" },
                new LlmModelInfo { Id = "gemini-3.5-flash-lite", ContextWindow = 32768, LimitsUserSet = true }
            }
        }, null);

        var stored = (await settings.GetProviderAsync("gemini"))!;

        Assert.Equal(1_048_576, stored.Models[0].ContextWindow);
        Assert.Equal(65_536, stored.Models[0].MaxOutputTokens);
        Assert.Equal(32768, stored.Models[1].ContextWindow);
        Assert.True(stored.Models[1].LimitsUserSet);
    }

    public void Dispose() => _host.Dispose();
}
