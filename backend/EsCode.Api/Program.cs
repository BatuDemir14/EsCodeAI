using System.Text.Json;
using EsCode.Api.Infrastructure;
using EsCode.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Loopback only: an explicit --urls / ASPNETCORE_URLS is honoured, but never for a non-loopback address.
builder.WebHost.UseUrls(LoopbackEndpoints.Resolve(builder.Configuration["urls"]));

builder.Services.AddControllers()
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    });

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy
            .WithOrigins(LocalOrigins.AllowedOrigins)
            .WithHeaders("Authorization", "Content-Type")
            .AllowAnyMethod();
    });
});

builder.Services.AddSingleton(ApiSessionToken.FromEnvironment());
builder.Services.AddSingleton<WorkspaceRootResolver>();
builder.Services.AddEsCodeCore();
builder.Services.AddHostedService<CodeIndexWorker>();
builder.Services.AddHostedService<McpStartupWorker>();
builder.Services.AddHostedService<BackgroundJobStartupWorker>();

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
