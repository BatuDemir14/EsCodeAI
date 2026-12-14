using System.Collections.Concurrent;
using System.Text.Json;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// JSON-RPC 2.0 over the LSP base protocol on a pair of streams (the server's stdout and stdin). Requests carry a
/// time limit; server-to-client requests get a minimal answer so a server never waits on us; notifications go to
/// the callback. A malformed frame ends the connection (the server is then treated as crashed).
/// </summary>
public sealed class LspConnection : IAsyncDisposable
{
    private const int MethodNotFound = -32601;

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly Action<string, JsonElement> _onNotification;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private long _nextId;
    private Task _readLoop = Task.CompletedTask;

    public LspConnection(Stream input, Stream output, Action<string, JsonElement> onNotification)
    {
        _input = input;
        _output = output;
        _onNotification = onNotification;
    }

    /// <summary>Completes when the server's output ends (exit, crash or a broken frame).</summary>
    public Task Completion => _readLoop;

    public void Start() => _readLoop = Task.Run(ReadLoopAsync);

    public async Task<JsonElement> RequestAsync(string method, object? parameters, TimeSpan timeout, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            await WriteAsync(new { jsonrpc = "2.0", id, method, @params = parameters }, ct);
            return await tcs.Task.WaitAsync(timeout, ct);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public Task NotifyAsync(string method, object? parameters, CancellationToken ct = default) =>
        WriteAsync(new { jsonrpc = "2.0", method, @params = parameters }, ct);

    private async Task WriteAsync(object message, CancellationToken ct)
    {
        var frame = LspFrameDecoder.Encode(JsonSerializer.Serialize(message));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _closing.Token);
        await _writeLock.WaitAsync(linked.Token);
        try
        {
            await _output.WriteAsync(frame, linked.Token);
            await _output.FlushAsync(linked.Token);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        var decoder = new LspFrameDecoder();
        var buffer = new byte[16 * 1024];
        try
        {
            while (!_closing.IsCancellationRequested)
            {
                int read = await _input.ReadAsync(buffer, _closing.Token);
                if (read == 0) break;
                decoder.Append(buffer.AsSpan(0, read));
                while (decoder.TryReadMessage(out var json))
                {
                    await DispatchAsync(json);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException)
        {
            // The connection is over; pending requests fail below.
        }
        finally
        {
            foreach (var pending in _pending.Values)
            {
                pending.TrySetException(new IOException("The language server connection closed."));
            }
        }
    }

    private async Task DispatchAsync(string json)
    {
        JsonElement message;
        try
        {
            message = JsonElement.Parse(json);
        }
        catch (JsonException)
        {
            return;
        }
        if (message.ValueKind != JsonValueKind.Object) return;

        bool hasId = message.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.Number or JsonValueKind.String;
        string? method = message.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        var parameters = message.TryGetProperty("params", out var p) ? p : default;

        if (method is null)
        {
            if (hasId && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var responseId) && _pending.TryGetValue(responseId, out var tcs))
            {
                if (message.TryGetProperty("error", out var error))
                {
                    tcs.TrySetException(new IOException("Language server error: " + Truncate(error.GetRawText())));
                }
                else
                {
                    tcs.TrySetResult(message.TryGetProperty("result", out var result) ? result : default);
                }
            }
            return;
        }

        if (hasId)
        {
            await AnswerServerRequestAsync(id, method, parameters);
            return;
        }

        try
        {
            _onNotification(method, parameters);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failing listener must not end the connection.
        }
    }

    /// <summary>Requests a server may send during start-up; anything else gets "method not found".</summary>
    private async Task AnswerServerRequestAsync(JsonElement id, string method, JsonElement parameters)
    {
        object reply = method switch
        {
            "workspace/configuration" => new { jsonrpc = "2.0", id, result = ConfigurationNulls(parameters) },
            "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create"
                or "window/showMessageRequest" or "workspace/workspaceFolders" => new { jsonrpc = "2.0", id, result = (object?)null },
            _ => new { jsonrpc = "2.0", id, error = new { code = MethodNotFound, message = "Not supported by EsCode." } }
        };
        try
        {
            await WriteAsync(reply, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The server went away.
        }
    }

    private static object?[] ConfigurationNulls(JsonElement parameters)
    {
        int count = parameters.ValueKind == JsonValueKind.Object &&
                    parameters.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.GetArrayLength()
            : 0;
        return new object?[Math.Min(count, 100)];
    }

    private static string Truncate(string text) => text.Length <= 300 ? text : text[..300];

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        try
        {
            await _readLoop.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            // The stream did not unblock; the process kill closes it.
        }
        _closing.Dispose();
        _writeLock.Dispose();
    }
}
