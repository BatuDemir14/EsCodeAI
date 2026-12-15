using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Checkpoints;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Sessions;

/// <summary>
/// Branches a chat at one of its user messages (issue #60), the way a "files + chat" rewind would cut it, but into
/// a new session: the original keeps every message. The fork holds copies of the messages before that user
/// message; the message itself is handed back as <see cref="ChatForkResult.Prompt"/> so the user can edit and send
/// it again.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Copies get new ids, so turn traces (keyed by message and session id) and checkpoints (keyed by session id)
/// stay with the original. The fork has no restore points of its own until its first turn: files are never rewound
/// by a fork, and restoring the original's checkpoints from the fork is not possible.</item>
/// <item>Compaction state is carried with the same rules as a rewind (<see cref="ChatRewindPlanner"/>): summaries
/// that lie before the cut are copied, and copied messages whose summary lies after the cut are un-flagged so the
/// model gets them verbatim again.</item>
/// <item>The to-do list lives on assistant messages, so the fork's list is the one that stood at the cut.</item>
/// <item>Workspace, mode, permission mode, provider and model are copied; pinning and web-domain approvals are not.</item>
/// </list>
/// </remarks>
public sealed class ChatSessionForker
{
    private const string UserRole = "user";

    private readonly IChatRepository _chats;

    public ChatSessionForker(IChatRepository chats)
    {
        _chats = chats;
    }

    public async Task<ChatForkResult> ForkAsync(string sessionId, string messageId, CancellationToken ct = default)
    {
        var original = await _chats.GetSessionAsync(sessionId, ct);
        if (original is null) return new ChatForkResult(ChatForkStatus.SessionNotFound);

        var at = original.Messages.FindIndex(m => string.Equals(m.Id, messageId, StringComparison.Ordinal));
        if (at < 0 || !string.Equals(original.Messages[at].Role, UserRole, StringComparison.Ordinal))
        {
            return new ChatForkResult(ChatForkStatus.MessageNotFound);
        }

        var plan = ChatRewindPlanner.Plan(original.Messages, messageId, DateTime.MaxValue);
        var reactivated = plan.Reactivated.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var now = DateTime.UtcNow;
        var fork = new ChatSession
        {
            Title = ForkTitle(original.Title),
            WorkspacePath = original.WorkspacePath,
            WorkspaceId = original.WorkspaceId,
            ActiveModeId = original.ActiveModeId,
            PermissionMode = original.PermissionMode,
            ProviderId = original.ProviderId,
            ModelId = original.ModelId,
            ForkedFromSessionId = original.Id,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        foreach (var message in original.Messages.Take(at))
        {
            var copy = Copy(message);
            copy.Id = Guid.NewGuid().ToString("N");
            copy.SessionId = fork.Id;
            if (reactivated.Contains(message.Id)) copy.IsCompacted = false;
            fork.Messages.Add(copy);
        }

        await _chats.CreateForkAsync(fork, fork.Messages, ct);
        return new ChatForkResult(ChatForkStatus.Forked, fork, plan.RestoredPrompt);
    }

    private static string ForkTitle(string title)
    {
        const string Suffix = " (dal)";
        var trimmed = title.Trim();
        return trimmed.EndsWith(Suffix, StringComparison.Ordinal) ? trimmed : trimmed + Suffix;
    }

    private static ChatMessage Copy(ChatMessage message) =>
        JsonSerializer.Deserialize<ChatMessage>(JsonSerializer.SerializeToUtf8Bytes(message))!;
}
