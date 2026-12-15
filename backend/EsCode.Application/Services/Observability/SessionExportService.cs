using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using EsCode.Application.Interfaces;
using EsCode.Application.Models.Observability;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Builds a session export from what is stored (messages, traces, settings) and the secrets the app holds. The
/// result is text only: the database, the key store and the opt-in full request texts are never read into it.
/// </summary>
public sealed class SessionExportService : ISessionExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // Turkish text stays readable in the file; the export is never embedded in HTML.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IChatRepository _chats;
    private readonly ITurnTraceRepository _traces;
    private readonly ISettingsService _settings;
    private readonly IEnumerable<IKnownSecretSource> _secretSources;

    public SessionExportService(
        IChatRepository chats,
        ITurnTraceRepository traces,
        ISettingsService settings,
        IEnumerable<IKnownSecretSource> secretSources)
    {
        _chats = chats;
        _traces = traces;
        _settings = settings;
        _secretSources = secretSources;
    }

    public async Task<SessionExportFiles?> ExportAsync(string sessionId, CancellationToken ct = default)
    {
        var session = await _chats.GetSessionAsync(sessionId, ct);
        if (session is null) return null;

        var roots = string.IsNullOrWhiteSpace(session.WorkspacePath) ? new List<string>() : [session.WorkspacePath];
        var sources = _secretSources.ToList();
        var literals = new List<string>();
        foreach (var source in sources)
        {
            literals.AddRange(await source.GetSecretValuesAsync(roots, ct));
        }
        var redactor = new SecretRedactor(
            literals,
            candidate => sources.Any(s => s.IsSecret(candidate)),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        var document = SessionExportBuilder.Build(
            session,
            await _traces.GetBySessionAsync(sessionId, ct),
            await _settings.GetSettingsAsync(ct),
            await _settings.GetProvidersAsync(ct),
            redactor,
            CurrentApp(),
            DateTime.UtcNow);

        // The rendered files get one more pass: a secret split across fields by the cap is still caught as a whole here.
        var json = redactor.Redact(JsonSerializer.Serialize(document, JsonOptions));
        var markdown = redactor.Redact(SessionExportMarkdown.Render(document));
        return new SessionExportFiles(FileBaseName(session.Id, document.ExportedAtUtc), json, markdown);
    }

    private static SessionExportDocument.AppInfo CurrentApp()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(SessionExportService).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        int plus = version.IndexOf('+', StringComparison.Ordinal);
        return new SessionExportDocument.AppInfo(
            "EsCode",
            plus > 0 ? version[..plus] : version,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.FrameworkDescription);
    }

    private static string FileBaseName(string sessionId, DateTime nowUtc) =>
        $"escode-oturum-{new string(sessionId.Where(char.IsAsciiLetterOrDigit).Take(8).ToArray())}-{nowUtc:yyyyMMdd-HHmmss}";
}
