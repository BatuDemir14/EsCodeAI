using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Runs the automatic verification of the files changed in a turn, reports it as a <c>verify_changes</c>
/// tool call, and either closes the turn (pass) or requests a repair round from the model (fail).
/// </summary>
public sealed class VerificationCoordinator : IVerificationCoordinator
{
    private readonly ICodeVerificationService _codeVerificationService;
    private readonly LlmTurnStreamer _llmTurnStreamer;

    public VerificationCoordinator(ICodeVerificationService codeVerificationService, LlmTurnStreamer llmTurnStreamer)
    {
        _codeVerificationService = codeVerificationService;
        _llmTurnStreamer = llmTurnStreamer;
    }

    public bool ShouldVerify(AgentTurnState state) =>
        state.PendingUnverifiedDiffs &&
        state.CreatedDiffs.Count > 0 &&
        state.Mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles);

    public async IAsyncEnumerable<AgentStreamEvent> VerifyAsync(AgentTurnState state, string turnText, int iteration)
    {
        state.VerificationRepairRequested = false;

        var verifyCallId = "verify-" + Guid.NewGuid().ToString("N")[..8];
        var verifyPending = new ToolExecutionRecord
        {
            CallId = verifyCallId,
            ToolName = "verify_changes",
            ArgumentsJson = JsonSerializer.Serialize(new
            {
                attempt = state.VerificationFixCycles + 1,
                files = state.CreatedDiffs.Select(d => d.RelativePath).ToArray()
            })
        };
        yield return new AgentStreamEvent("tool_start", Tool: verifyPending);

        var verifyResult = await VerifyPerRootAsync(state);
        state.TotalVerifyMs += verifyResult.DurationMs;
        state.VerificationOutcome = verifyResult.Executed
            ? (verifyResult.Passed ? $"pass:{verifyResult.CheckerName}" : $"fail:{verifyResult.CheckerName}")
            : $"deferred:{verifyResult.CheckerName}";

        var verifyRecord = new ToolExecutionRecord
        {
            CallId = verifyCallId,
            ToolName = "verify_changes",
            ArgumentsJson = verifyPending.ArgumentsJson,
            Allowed = true,
            Success = verifyResult.Passed,
            DurationMs = verifyResult.DurationMs,
            ResultContent = verifyResult.Summary
        };
        state.ExecutedTools.Add(verifyRecord);
        yield return new AgentStreamEvent("tool_result", Tool: verifyRecord);

        if (verifyResult.Passed)
        {
            state.PendingUnverifiedDiffs = false;
            state.LastVerificationFailed = false;
            await foreach (var evt in ReportPassAsync(state, verifyResult, turnText))
            {
                yield return evt;
            }
            yield break;
        }

        state.LastVerificationFailed = true;
        if (state.VerificationFixCycles < AgentTurnState.MaxVerificationFixCycles &&
            iteration + 1 < AgentTurnState.HardMaxToolIterationsCeiling)
        {
            state.VerificationFixCycles++;
            state.ExtendIterationsIfAtLimit(iteration, 8);
            state.LlmMessages.Add(new LlmChatMessage("assistant", turnText));
            state.LlmMessages.Add(new LlmChatMessage(
                "user",
                $"AUTOMATIC VERIFICATION FAILED (attempt {state.VerificationFixCycles}/{AgentTurnState.MaxVerificationFixCycles}, {verifyResult.CheckerName}):\n{verifyResult.Summary}\n\nFix the reported error(s) or missing project manifests/dependencies using `batch_write_files`, `write_file`, or `edit_file`. Your repaired changes will be re-verified automatically."));
            state.VerificationRepairRequested = true;
            yield break;
        }

        yield return state.AppendDelta(
            $"\n\n> ⚠️ **Doğrulama hatası giderilemedi ({verifyResult.CheckerName}):** Otomatik kontrol başarısız oldu. Lütfen değişiklikleri inceleyin.");
    }

    private async IAsyncEnumerable<AgentStreamEvent> ReportPassAsync(
        AgentTurnState state,
        VerificationResult verifyResult,
        string turnText)
    {
        if (!verifyResult.Executed && verifyResult.Summary.Contains("terminal approval", StringComparison.OrdinalIgnoreCase))
        {
            yield return state.AppendDelta(
                "\n\n> ⚠️ **Derleme/Test Doğrulaması Çalıştırılmadı:** Terminal onayı verilmediği için `npm run build` / `dotnet build` atlandı. Çalıştırmadan önce lütfen terminalden `npm run build` ile doğrulayın.");
            yield break;
        }

        // If the model ended its final turn with empty/too-short text (leaving an earlier
        // mid-turn phrase like "Hemen düzeltiyorum:" hanging), generate a crisp final delivery summary!
        if (turnText.Trim().Length < 40 && state.CreatedDiffs.Count > 0)
        {
            var fileList = string.Join(", ", state.CreatedDiffs.Select(d => $"`{d.RelativePath}`").Distinct().Take(12));
            state.LlmMessages.Add(new LlmChatMessage(
                "user",
                $"ALL EDITS AND AUTOMATIC VERIFICATION SUCCEEDED ({verifyResult.Summary}). Modified files: {fileList}. Write a concise final delivery summary in the user's language stating: (1) what was fixed/built, (2) which build/test verification passed, and (3) how to run the project. Do NOT call any tools."));

            if (state.FullAssistantText.Length > 0)
            {
                yield return state.AppendDelta("\n\n");
            }

            bool summaryAdded = false;
            await foreach (var evt in _llmTurnStreamer.StreamFollowUpAsync(state, 600))
            {
                summaryAdded = true;
                yield return evt;
            }

            if (!summaryAdded)
            {
                yield return state.AppendDelta(
                    $"✅ **Tamamlandı ve Doğrulandı:** {state.CreatedDiffs.Count} dosya güncellendi ({fileList}). Doğrulama sonucu: {verifyResult.Summary}");
            }
        }
        else if (verifyResult.Executed)
        {
            yield return state.AppendDelta($"\n\n✅ **Doğrulama Geçti:** {verifyResult.Summary}");
        }
    }

    /// <summary>
    /// Verifies the changed files root by root: each root is its own project, so a checker must run in the
    /// folder that owns the files. With a single root this is exactly one call, as before.
    /// </summary>
    private async Task<VerificationResult> VerifyPerRootAsync(AgentTurnState state)
    {
        var groups = state.CreatedDiffs
            .GroupBy(
                d => string.IsNullOrWhiteSpace(d.WorkspacePath) ? state.Workspace : d.WorkspacePath,
                StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count <= 1)
        {
            return await _codeVerificationService.VerifyChangesAsync(
                groups.Count == 1 ? groups[0].Key : state.Workspace,
                state.CreatedDiffs,
                state.Settings,
                state.Session.Id,
                state.LinkedCt);
        }

        var results = new List<(string Root, VerificationResult Result)>();
        foreach (var group in groups)
        {
            var result = await _codeVerificationService.VerifyChangesAsync(
                group.Key, group.ToList(), state.Settings, state.Session.Id, state.LinkedCt);
            results.Add((group.First().RootName ?? group.Key, result));
        }

        return new VerificationResult(
            results.Any(r => r.Result.Executed),
            results.All(r => r.Result.Passed),
            string.Join("+", results.Select(r => r.Result.CheckerName).Distinct()),
            string.Join("\n\n", results.Select(r => $"[{r.Root}] {r.Result.Summary}")),
            results.Sum(r => r.Result.DurationMs));
    }
}
