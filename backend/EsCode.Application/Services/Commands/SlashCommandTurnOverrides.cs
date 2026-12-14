using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Commands;

/// <summary>
/// What a command file may change about the turn it starts, by source:
/// <list type="bullet">
/// <item><b>workspace</b> (<c>.escode/commands</c>, untrusted project content): its text only, plus a mode that
/// grants no permission the chosen mode lacks. Its <c>model</c> is always ignored (with a notice): a repository
/// must not be able to send the user's code to another model or provider.</item>
/// <item><b>user</b> (the user's own data directory): the same narrowing mode rule, and a model only when the
/// user's chosen provider offers that model id; the provider never changes.</item>
/// <item><b>builtin</b>: sets nothing.</item>
/// </list>
/// No command can set tools, the approval policy, the thinking level or the turn limits. Every invocation is
/// announced with its source.
/// </summary>
public static class SlashCommandTurnOverrides
{
    public static string SourceLabel(string source) => source switch
    {
        SlashCommand.BuiltInSource => "yerleşik",
        SlashCommand.UserSource => "kullanıcı",
        SlashCommand.WorkspaceSource => "proje",
        _ => source
    };

    /// <summary>The mode for the turn: the chosen one, or a narrower one the command asks for.</summary>
    public static async Task<ModeProfile> ApplyModeAsync(
        SlashCommandInvocation? invocation,
        ModeProfile chosenMode,
        IModePolicyService modes,
        List<string> notices,
        CancellationToken ct)
    {
        if (invocation is null) return chosenMode;
        var command = invocation.Command;
        notices.Add($"/{command.InvocationName} komutu çalıştırıldı (kaynak: {SourceLabel(command.Source)}).");

        if (command.ModeId is not { } requestedModeId ||
            string.Equals(requestedModeId, chosenMode.Id, StringComparison.OrdinalIgnoreCase))
        {
            return chosenMode;
        }

        var requested = (await modes.GetAllModesAsync(ct))
            .FirstOrDefault(m => string.Equals(m.Id, requestedModeId, StringComparison.OrdinalIgnoreCase));
        if (requested is null)
        {
            notices.Add($"/{command.InvocationName} komutu bilinmeyen '{requestedModeId}' modunu istiyor; seçili mod ({chosenMode.Name}) kullanıldı.");
            return chosenMode;
        }
        if ((requested.Permissions & ~chosenMode.Permissions) != 0)
        {
            notices.Add($"/{command.InvocationName} komutu '{requested.Name}' modunu istiyor; bu mod seçili moddan ({chosenMode.Name}) daha geniş izinli olduğu için seçili mod kullanıldı.");
            return chosenMode;
        }

        notices.Add($"/{command.InvocationName} komutu modu '{requested.Name}' olarak daralttı.");
        return requested;
    }

    /// <summary>The model for the turn: the chosen one, or (user commands only) another model of the chosen provider.</summary>
    public static string ApplyModel(
        SlashCommandInvocation? invocation,
        LlmProviderConfig chosenProvider,
        string chosenModelId,
        List<string> notices)
    {
        if (invocation?.Command is not { ModelId: { } requestedModel } command ||
            string.Equals(requestedModel, chosenModelId, StringComparison.OrdinalIgnoreCase))
        {
            return chosenModelId;
        }

        if (command.Source != SlashCommand.UserSource)
        {
            notices.Add($"/{command.InvocationName} bir proje komutu; model ayarı ('{requestedModel}') yok sayıldı, seçili model ({chosenModelId}) kullanıldı.");
            return chosenModelId;
        }

        bool offered =
            string.Equals(chosenProvider.DefaultModel, requestedModel, StringComparison.OrdinalIgnoreCase) ||
            chosenProvider.Models.Any(m => string.Equals(m.Id, requestedModel, StringComparison.OrdinalIgnoreCase));
        if (!offered)
        {
            notices.Add($"/{command.InvocationName} komutu '{requestedModel}' modelini istiyor; seçili sağlayıcıda ({chosenProvider.Name}) bulunmadığı için seçili model ({chosenModelId}) kullanıldı.");
            return chosenModelId;
        }

        notices.Add($"/{command.InvocationName} komutu bu tur için '{requestedModel}' modelini kullanıyor (sağlayıcı: {chosenProvider.Name}).");
        return requestedModel;
    }
}
