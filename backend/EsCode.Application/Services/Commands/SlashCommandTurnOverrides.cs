using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Commands;

/// <summary>
/// Applies the <c>mode</c> and <c>model</c> a command file asks for, within what the user already chose: a
/// command may switch to a mode that grants no permission the chosen mode lacks (so a project's command can
/// narrow, never widen, what the agent may do) and to a model an enabled provider offers. Anything else is
/// ignored with a notice. Tools, approval policy and turn limits are never taken from a command.
/// </summary>
public static class SlashCommandTurnOverrides
{
    public static async Task<(ModeProfile Mode, string? ModelId, List<string> Notices)> ApplyAsync(
        SlashCommandInvocation? invocation,
        ModeProfile chosenMode,
        string? chosenModelId,
        IModePolicyService modes,
        ISettingsService settings,
        CancellationToken ct)
    {
        var notices = new List<string>();
        if (invocation is null) return (chosenMode, chosenModelId, notices);
        var command = invocation.Command;
        var mode = chosenMode;
        var modelId = chosenModelId;

        if (command.ModeId is { } requestedModeId &&
            !string.Equals(requestedModeId, chosenMode.Id, StringComparison.OrdinalIgnoreCase))
        {
            var requested = (await modes.GetAllModesAsync(ct))
                .FirstOrDefault(m => string.Equals(m.Id, requestedModeId, StringComparison.OrdinalIgnoreCase));
            if (requested is null)
            {
                notices.Add($"/{command.Name} komutu bilinmeyen '{requestedModeId}' modunu istiyor; seçili mod ({chosenMode.Name}) kullanıldı.");
            }
            else if ((requested.Permissions & ~chosenMode.Permissions) != 0)
            {
                notices.Add($"/{command.Name} komutu '{requested.Name}' modunu istiyor; bu mod seçili moddan ({chosenMode.Name}) daha geniş izinli olduğu için seçili mod kullanıldı.");
            }
            else
            {
                mode = requested;
            }
        }

        if (command.ModelId is { } requestedModel &&
            !string.Equals(requestedModel, chosenModelId, StringComparison.OrdinalIgnoreCase))
        {
            var offered = (await settings.GetProvidersAsync(ct)).Any(p =>
                p.IsEnabled &&
                (string.Equals(p.DefaultModel, requestedModel, StringComparison.OrdinalIgnoreCase) ||
                 p.Models.Any(m => string.Equals(m.Id, requestedModel, StringComparison.OrdinalIgnoreCase))));
            if (offered)
            {
                modelId = requestedModel;
            }
            else
            {
                notices.Add($"/{command.Name} komutu '{requestedModel}' modelini istiyor; etkin bir sağlayıcıda bulunmadığı için seçili model kullanıldı.");
            }
        }

        return (mode, modelId, notices);
    }
}
