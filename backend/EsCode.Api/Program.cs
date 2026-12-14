using System.Text.Json;
using EsCode.Api.Infrastructure;
using EsCode.Application.Interfaces;
using EsCode.Infrastructure;
using Microsoft.AspNetCore.Cors.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Loopback only: an explicit --urls / ASPNETCORE_URLS is honoured, but never for a non-loopback address.
builder.WebHost.UseUrls(LoopbackEndpoints.Resolve(builder.Configuration["urls"]));

builder.Services.AddControllers()
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });

// Packaged desktop builds allow only their file:// page; a source checkout also allows the Vite dev server.
builder.Services.AddSingleton(LocalOriginPolicy.FromEnvironment());
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<LocalOriginPolicy>((options, origins) =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy
            .WithOrigins([.. origins.AllowedOrigins])
            .WithHeaders("Authorization", "Content-Type")
            .AllowAnyMethod();
    });
});

builder.Services.AddSingleton(ApiSessionToken.FromEnvironment());
builder.Services.AddSingleton<WorkspaceRootResolver>();
builder.Services.AddSingleton<IKnownSecretSource, ApiTokenSecretSource>();
builder.Services.AddEsCodeCore();
builder.Services.AddHostedService<CodeIndexWorker>();
builder.Services.AddHostedService<McpStartupWorker>();
builder.Services.AddHostedService<BackgroundJobStartupWorker>();
builder.Services.AddHostedService<ParentProcessWatcher>();

var app = builder.Build();

if (!app.Services.GetRequiredService<ApiSessionToken>().WasSupplied)
{
    app.Logger.LogWarning(
        "{Variable} was not set by the launcher. A random session token was generated that no client knows, " +
        "so every API call except /api/health will be rejected with 401.",
        ApiSessionToken.EnvironmentVariable);
}

app.UseMiddleware<UnhandledExceptionMiddleware>();
app.UseMiddleware<LocalRequestGuardMiddleware>();
app.UseCors();
app.UseMiddleware<ApiTokenMiddleware>();
app.MapControllers();

app.Run();

public partial class Program { }
