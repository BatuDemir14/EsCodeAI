using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// One language-server process for one workspace root: started over stdio from an argument array (no shell) in
/// the root folder with a scrubbed environment; files are synced with full-text <c>didOpen</c>/<c>didChange</c>;
/// published diagnostics are mapped to root-relative paths (others dropped). A crash is followed by a bounded
/// number of restarts after a delay; stopping asks for <c>shutdown</c>/<c>exit</c> and then kills the process tree.
/// </summary>
internal sealed class LanguageServerSession : IAsyncDisposable
{
    private readonly LanguageServerDefinition _definition;
    private readonly string _rootPath;
    private readonly string _executable;
    private readonly LanguageServerOptions _options;
    private readonly Action<string, IReadOnlyList<DiagnosticEntry>> _onDiagnostics;
    private readonly Action _onStateChanged;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly LanguageServerDocuments _documents;
    private readonly StringBuilder _stderrTail = new();

    private Process? _process;
    private LspConnection? _connection;
    private int _restarts;
    private volatile bool _stopping;

    public LanguageServerSession(
        LanguageServerDefinition definition,
        string rootPath,
        string executable,
        LanguageServerOptions options,
        Action<string, IReadOnlyList<DiagnosticEntry>> onDiagnostics,
        Action onStateChanged)
    {
        _definition = definition;
        _rootPath = rootPath;
        _executable = executable;
        _options = options;
        _onDiagnostics = onDiagnostics;
        _onStateChanged = onStateChanged;
        _documents = new LanguageServerDocuments(options.MaxOpenDocuments);
    }

    public string State { get; private set; } = LanguageServerStates.Idle;
    public string? Message { get; private set; }
    public int? ProcessId { get; private set; }
    public long LastUsedTicks { get; private set; } = Environment.TickCount64;

    public void Touch() => LastUsedTicks = Environment.TickCount64;

    /// <summary>Starts the process in the background (the caller never waits for start-up).</summary>
    public void Start()
    {
        if (State is LanguageServerStates.Starting or LanguageServerStates.Running) return;
        SetState(LanguageServerStates.Starting, null);
        _ = Task.Run(StartCoreAsync);
    }

    /// <summary>Records the file's text and sends it when the server runs (or once it has started).</summary>
    public async Task<Task<IReadOnlyList<DiagnosticEntry>>> SyncAsync(
        string relativePath, string fullPath, string languageId, string text, CancellationToken ct)
    {
        Touch();
        await _gate.WaitAsync(ct);
        try
        {
            var (document, evicted) = _documents.Update(relativePath, LspUris.FromPath(fullPath), languageId, text);
            var publish = _documents.AwaitNextPublish(relativePath);
            if (State == LanguageServerStates.Running && _connection is { } connection)
            {
                if (evicted is not null) await TrySendAsync(connection, "textDocument/didClose", new { textDocument = new { uri = evicted.Uri } }, ct);
                await SendDocumentAsync(connection, document, ct);
            }
            return publish;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartCoreAsync()
    {
        try
        {
            var process = StartProcess();
            var connection = new LspConnection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, OnNotification);
            _process = process;
            _connection = connection;
            ProcessId = process.Id;
            connection.Start();
            _ = connection.Completion.ContinueWith(_ => OnConnectionEndedAsync(process), TaskScheduler.Default).Unwrap();

            await connection.RequestAsync("initialize", InitializeParams(), _options.InitializeTimeout);
            await connection.NotifyAsync("initialized", new { });

            await _gate.WaitAsync();
            try
            {
                if (_stopping) return;
                SetState(LanguageServerStates.Running, null);
                foreach (var document in _documents.All)
                {
                    document.OpenOnServer = false;
                    await SendDocumentAsync(connection, document, CancellationToken.None);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or TimeoutException or InvalidOperationException or ObjectDisposedException)
        {
            if (_stopping) return;
            // The process ended during start-up: the crash handling (restart or failed) takes over.
            if (_connection is { Completion.IsCompleted: true }) return;
            await KillAsync();
            SetState(LanguageServerStates.Failed, Describe(ex));
        }
    }

    private Process StartProcess()
    {
        var psi = new ProcessStartInfo
        {
            FileName = _executable,
            WorkingDirectory = _rootPath,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in _definition.Arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        LanguageServerEnvironment.Scrub(psi.Environment);

        var process = new Process { StartInfo = psi };
        process.ErrorDataReceived += (_, e) => AppendStderr(e.Data);
        process.Start();
        process.BeginErrorReadLine();
        return process;
    }

    private async Task OnConnectionEndedAsync(Process process)
    {
        if (_stopping || !ReferenceEquals(process, _process)) return;
        await KillAsync();
        if (_restarts >= _options.MaxRestarts)
        {
            SetState(LanguageServerStates.Failed, "Dil sunucusu beklenmedik şekilde kapandı." + StderrSuffix());
            return;
        }

        _restarts++;
        SetState(LanguageServerStates.Starting, $"Dil sunucusu kapandı; yeniden başlatılıyor ({_restarts}/{_options.MaxRestarts}).");
        await Task.Delay(_options.RestartDelay);
        if (_stopping) return;
        await StartCoreAsync();
    }

    private void OnNotification(string method, JsonElement parameters)
    {
        if (method != "textDocument/publishDiagnostics") return;
        var (uri, diagnostics) = LspDiagnosticParser.Parse(parameters);
        var path = LspUris.ToPath(uri, OperatingSystem.IsWindows());
        var relative = path is null ? null : RootRelativePaths.Relative(_rootPath, path);
        if (relative is null) return; // outside the workspace root: dropped

        var key = _documents.Find(uri) ?? relative;
        _documents.CompletePublish(key, diagnostics);
        _onDiagnostics(key, diagnostics);
    }

    private static async Task SendDocumentAsync(LspConnection connection, LanguageServerDocument document, CancellationToken ct)
    {
        if (!document.OpenOnServer)
        {
            await TrySendAsync(connection, "textDocument/didOpen", new
            {
                textDocument = new { uri = document.Uri, languageId = document.LanguageId, version = document.Version, text = document.Text }
            }, ct);
            document.OpenOnServer = true;
            return;
        }

        await TrySendAsync(connection, "textDocument/didChange", new
        {
            textDocument = new { uri = document.Uri, version = document.Version },
            contentChanges = new[] { new { text = document.Text } }
        }, ct);
    }

    private static async Task TrySendAsync(LspConnection connection, string method, object parameters, CancellationToken ct)
    {
        try
        {
            await connection.NotifyAsync(method, parameters, ct);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The server is gone; the crash handling restarts it and re-sends the open files.
        }
    }

    private object InitializeParams() => new
    {
        processId = Environment.ProcessId,
        clientInfo = new { name = "EsCode" },
        initializationOptions = _definition.InitializationOptions?.Invoke(_rootPath, _executable),
        rootUri = LspUris.FromPath(_rootPath),
        rootPath = _rootPath,
        workspaceFolders = new[] { new { uri = LspUris.FromPath(_rootPath), name = Path.GetFileName(Path.TrimEndingDirectorySeparator(_rootPath)) } },
        capabilities = new
        {
            textDocument = new
            {
                synchronization = new { dynamicRegistration = false, didSave = false, willSave = false },
                publishDiagnostics = new { relatedInformation = false, versionSupport = false }
            },
            workspace = new { configuration = true, workspaceFolders = true },
            window = new { workDoneProgress = false }
        }
    };

    public async Task StopAsync()
    {
        _stopping = true;
        var connection = _connection;
        if (connection is not null && State == LanguageServerStates.Running)
        {
            try
            {
                await connection.RequestAsync("shutdown", null, _options.ShutdownTimeout);
                await connection.NotifyAsync("exit", null);
                if (_process is { } process) await process.WaitForExitAsync().WaitAsync(_options.ShutdownTimeout);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                // Not answering: killed below.
            }
        }
        await KillAsync();
        SetState(LanguageServerStates.Stopped, null);
    }

    private async Task KillAsync()
    {
        var process = _process;
        var connection = _connection;
        _process = null;
        _connection = null;
        ProcessId = null;
        if (process is not null)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // Already gone.
            }
        }
        if (connection is not null) await connection.DisposeAsync();
        process?.Dispose();
    }

    private void SetState(string state, string? message)
    {
        State = state;
        Message = message;
        _onStateChanged();
    }

    private void AppendStderr(string? line)
    {
        if (string.IsNullOrEmpty(line)) return;
        lock (_stderrTail)
        {
            _stderrTail.Append(line).Append('\n');
            if (_stderrTail.Length > 2000) _stderrTail.Remove(0, _stderrTail.Length - 2000);
        }
    }

    private string StderrSuffix()
    {
        lock (_stderrTail)
        {
            var tail = _stderrTail.ToString().Trim();
            return tail.Length == 0 ? string.Empty : " " + (tail.Length <= 300 ? tail : tail[^300..]);
        }
    }

    private string Describe(Exception ex) => ex switch
    {
        TimeoutException => "Dil sunucusu başlangıçta yanıt vermedi.",
        Win32Exception => "Dil sunucusu başlatılamadı: " + ex.Message,
        _ => "Dil sunucusu başlatılamadı: " + (ex.Message.Length <= 300 ? ex.Message : ex.Message[..300]) + StderrSuffix()
    };

    public async ValueTask DisposeAsync()
    {
        // The gate is not disposed: a sync racing with the stop may still release it.
        await StopAsync();
    }
}
