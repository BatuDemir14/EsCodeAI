using System.Collections.Concurrent;
using System.Net;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure;
using EsCode.Infrastructure.Tools;
using EsCode.Infrastructure.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EsCode.Tests.Web;

/// <summary>
/// The real <c>web_fetch</c> composition (approval service, settings, audit log over a temp database) with an
/// in-memory web server and a fake resolver. <see cref="Listen"/> plays the chat window: it records every approval
/// request and answers it from <see cref="Answers"/> (rejecting when the queue is empty).
/// </summary>
internal sealed class WebFetchTestHost : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "escode-webfetch-" + Guid.NewGuid().ToString("N")[..10]);
    private readonly ServiceProvider _provider;

    public WebFetchTestHost(InMemoryWebServer server, IWebHostResolver? resolver = null, string? databasePath = null)
    {
        Directory.CreateDirectory(_tempDir);
        Resolver = resolver ?? new FakeWebHostResolver((_, _) => [IPAddress.Parse("93.184.215.14")]);
        var services = new ServiceCollection();
        services.AddEsCodeCore(databasePath ?? Path.Combine(_tempDir, "state.db"));
        services.RemoveAll<IWebHostResolver>();
        services.AddSingleton(Resolver);
        services.RemoveAll<IWebConnector>();
        services.AddSingleton<IWebConnector>(server);
        _provider = services.BuildServiceProvider();
    }

    public IWebHostResolver Resolver { get; }
    public ConcurrentQueue<TerminalApprovalDecision> Answers { get; } = new();
    public ConcurrentQueue<(string Session, PendingTerminalApprovalDto Request)> Asked { get; } = new();

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    public WebFetchTool Tool => _provider.GetServices<IToolHandler>().OfType<WebFetchTool>().Single();

    public IDisposable Listen(string sessionId)
    {
        var approvals = Get<ITerminalApprovalService>();
        return approvals.RegisterSessionListener(sessionId, request =>
        {
            Asked.Enqueue((sessionId, request));
            approvals.ResolveApproval(request.ApprovalId, Answers.TryDequeue(out var answer) ? answer : TerminalApprovalDecision.Reject);
        });
    }

    public Task<ToolExecutionResult> FetchAsync(string url, string? sessionId = "s1", string modeId = "agent") =>
        Tool.ExecuteAsync(
            System.Text.Json.JsonSerializer.Serialize(new { url }),
            new ToolExecutionContext(_tempDir, new ModeProfile { Id = modeId }, new AppSettings(), sessionId));

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Checkpoints.CheckpointTestSupport.DeleteDirectory(_tempDir);
        }
        catch (IOException)
        {
            // Ignore temp cleanup lock
        }
    }
}
