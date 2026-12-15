using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Diagnostics;

/// <summary>
/// After write_file / edit_file / batch_write_files: syncs the written files to their language servers and
/// waits a bounded time (<see cref="DiagnosticsFeedbackOptions.MaxWait"/>) for the errors they publish. A
/// missing, unapproved, slow or crashed server only means no diagnostics; it never fails or stalls the tool call.
/// Diagnostics are transient: they go into this tool result only, never into the system prompt or a summary.
/// </summary>
public sealed class EditDiagnosticsFeedback : IEditDiagnosticsFeedback
{
    private readonly ILanguageServerManager _servers;
    private readonly DiagnosticsFeedbackOptions _options;

    public EditDiagnosticsFeedback(ILanguageServerManager servers, DiagnosticsFeedbackOptions? options = null)
    {
        _servers = servers;
        _options = options ?? new DiagnosticsFeedbackOptions();
    }

    public async Task<string?> DescribeAfterEditAsync(
        IReadOnlyList<PendingDiffChange> changes,
        ToolExecutionContext context,
        CancellationToken ct = default)
    {
        // A staged (not applied) change is not on disk: the server would see the old file.
        if (!context.Settings.ApplyChangesImmediatelyWithCheckpoint || changes.Count == 0) return null;

        var files = changes
            .Where(c => !string.IsNullOrWhiteSpace(c.WorkspacePath) && !string.IsNullOrWhiteSpace(c.RelativePath))
            .Where(c => _servers.LanguageOf(c.RelativePath) is not null)
            .DistinctBy(c => (c.WorkspacePath, c.RelativePath))
            .Take(_options.MaxFiles)
            .ToList();
        if (files.Count == 0) return null;

        var clock = Stopwatch.StartNew();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(_options.MaxWait);

        var pending = new List<(PendingDiffChange Change, Task<IReadOnlyList<DiagnosticEntry>> Publish)>();
        foreach (var change in files)
        {
            DocumentSyncResult sync;
            try
            {
                sync = await _servers.SyncDocumentAsync(change.WorkspacePath, change.RelativePath, DiagnosticsTrigger.Agent, context, budget.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;
            }
            if (sync is { Accepted: true, NextPublish: not null })
            {
                pending.Add((change, sync.NextPublish));
            }
        }
        if (pending.Count == 0) return null;

        await WaitAsync(Task.WhenAll(pending.Select(p => p.Publish)), Remaining(clock), ct);
        if (pending.Any(p => p.Publish.IsCompleted) && _options.SettleTime > TimeSpan.Zero)
        {
            var settle = Remaining(clock) < _options.SettleTime ? Remaining(clock) : _options.SettleTime;
            if (settle > TimeSpan.Zero) await Task.Delay(settle, ct);
        }

        var answered = pending.Where(p => p.Publish.IsCompleted).ToList();
        if (answered.Count == 0) return null;

        bool multiRoot = context.Workspace.Roots.Count > 1;
        var errors = answered
            .SelectMany(p => LatestErrors(p.Change).Select(d => (Address(p.Change, multiRoot), d)))
            .ToList();

        if (errors.Count == 0)
        {
            return answered.Count == pending.Count ? DiagnosticsPromptFormatter.NoErrorsLine : null;
        }
        return DiagnosticsPromptFormatter.EditPreamble + "\n" +
               DiagnosticsPromptFormatter.Block(errors, _options.MaxEntries, includeSeverity: false);
    }

    /// <summary>The newest publish (it may have arrived during the settle time), errors only.</summary>
    private IEnumerable<DiagnosticEntry> LatestErrors(PendingDiffChange change) =>
        _servers.GetDiagnostics(change.WorkspacePath, change.RelativePath)
            .SelectMany(f => f.Diagnostics)
            .Where(d => d.Severity == DiagnosticSeverities.Error);

    private static string Address(PendingDiffChange change, bool multiRoot) =>
        multiRoot && !string.IsNullOrWhiteSpace(change.RootName) ? $"{change.RootName}:{change.RelativePath}" : change.RelativePath;

    private TimeSpan Remaining(Stopwatch clock)
    {
        var left = _options.MaxWait - clock.Elapsed;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private static async Task WaitAsync(Task task, TimeSpan timeout, CancellationToken ct)
    {
        if (timeout <= TimeSpan.Zero || task.IsCompleted) return;
        try
        {
            await task.WaitAsync(timeout, ct);
        }
        catch (TimeoutException)
        {
            // The server did not answer in time: report what arrived.
        }
    }
}
