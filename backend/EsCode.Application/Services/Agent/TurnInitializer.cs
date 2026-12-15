using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Agent.Todos;
using EsCode.Application.Services.Commands;
using EsCode.Application.Services.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Prepares a chat turn in the three steps the orchestrator interleaves with its first events:
/// resolve the turn (settings, mode, model, session, approved plan), build context and the main job,
/// then build the conversation and tool set.
/// </summary>
public sealed class TurnInitializer
{
    private readonly ISettingsService _settingsService;
    private readonly IModePolicyService _modePolicyService;
    private readonly IProviderModelResolver _providerModelResolver;
    private readonly IChatRepository _chatRepository;
    private readonly IContextAssembler _contextAssembler;
    private readonly IConversationHistoryBuilder _historyBuilder;
    private readonly PlanTurnHandler _planTurnHandler;
    private readonly IMultiAgentManager _multiAgentManager;
    private readonly IToolBroker _toolBroker;
    private readonly ILlmClientFactory _llmClientFactory;
    private readonly IWorkspaceRepository _workspaceRepository;
    private readonly ISlashCommandService _slashCommands;

    public TurnInitializer(
        ISettingsService settingsService,
        IModePolicyService modePolicyService,
        IProviderModelResolver providerModelResolver,
        IChatRepository chatRepository,
        IContextAssembler contextAssembler,
        IConversationHistoryBuilder historyBuilder,
        PlanTurnHandler planTurnHandler,
        IMultiAgentManager multiAgentManager,
        IToolBroker toolBroker,
        ILlmClientFactory llmClientFactory,
        IWorkspaceRepository workspaceRepository,
        ISlashCommandService slashCommands)
    {
        _slashCommands = slashCommands;
        _workspaceRepository = workspaceRepository;
        _settingsService = settingsService;
        _modePolicyService = modePolicyService;
        _providerModelResolver = providerModelResolver;
        _chatRepository = chatRepository;
        _contextAssembler = contextAssembler;
        _historyBuilder = historyBuilder;
        _planTurnHandler = planTurnHandler;
        _multiAgentManager = multiAgentManager;
        _toolBroker = toolBroker;
        _llmClientFactory = llmClientFactory;
    }

    /// <summary>Step 1: resolves settings, mode, provider/model, token budgets, the session and the approved plan.</summary>
    public async Task<AgentTurnState> CreateStateAsync(ChatTurnRequest request, CancellationToken ct = default)
    {
        var turnStopwatch = Stopwatch.StartNew();

        var settings = await _settingsService.GetSettingsAsync(ct);
        if (request.Background is not null)
        {
            // A background job writes into its own worktree; the user reviews the whole result before it is merged.
            settings.ApplyChangesImmediatelyWithCheckpoint = true;
        }
        var typedPrompt = request.UserPrompt ?? string.Empty;
        var (openWorkspace, isStoredWorkspace) = await ResolveWorkspaceAsync(request, settings, ct);
        var workspace = openWorkspace.Roots.FirstOrDefault()?.Path ?? string.Empty;
        var workspaceId = isStoredWorkspace ? openWorkspace.Id : null;

        // "/name args" of a known prompt command becomes the command's text before anything reads the prompt;
        // the chat keeps what the user typed. Unknown "/words" stay ordinary text.
        var slashCommand = _slashCommands.TryExpand(
            typedPrompt, openWorkspace.Roots.Select(r => r.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList());
        var userPromptText = slashCommand?.ExpandedText ?? typedPrompt;

        var chosenMode = await _modePolicyService.GetModeAsync(request.ModeId, ct);
        var setupNotices = new List<string>();
        var mode = await SlashCommandTurnOverrides.ApplyModeAsync(slashCommand, chosenMode, _modePolicyService, setupNotices, ct);

        // Provider and model always come from the user's own choice (and the mode they chose), never from a
        // command; a user-level command may only pick another model of that same provider.
        var (provider, apiKey, chosenModelId) = await _providerModelResolver.ResolveAsync(
            request.ProviderId ?? chosenMode.PreferredProviderId,
            request.ModelId ?? chosenMode.PreferredModelId,
            settings,
            ct);
        var modelId = ModelAvailability.ResolveUsableModel(
            provider,
            SlashCommandTurnOverrides.ApplyModel(slashCommand, provider, chosenModelId, setupNotices),
            setupNotices);

        var (availableInputBudget, maxOutputTokens) = TokenBudgetCalculator.Resolve(provider, modelId, settings);
        var thinkingLevel = ThinkingLevels.Parse(request.ThinkingLevel);
        availableInputBudget = TokenBudgetCalculator.ReserveForThinking(availableInputBudget, thinkingLevel);

        var session = await _chatRepository.GetSessionAsync(request.SessionId, ct);
        // Issue #55: the mode the client sent wins; otherwise the session's stored mode; a new session takes the default.
        var permissionMode = PermissionModes.Parse(request.PermissionMode)
            ?? PermissionModes.Parse(session?.PermissionMode)
            ?? PermissionModes.Normalize(settings.DefaultPermissionMode);
        if (session is null)
        {
            session = new ChatSession
            {
                Id = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId,
                Title = AgentText.BuildTitle(typedPrompt),
                WorkspacePath = workspace,
                WorkspaceId = workspaceId,
                ActiveModeId = mode.Id,
                PermissionMode = permissionMode,
                ProviderId = provider.Id,
                ModelId = modelId
            };
            await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        }
        else
        {
            session.ActiveModeId = mode.Id;
            session.PermissionMode = permissionMode;
            session.ProviderId = provider.Id;
            session.ModelId = modelId;
            if (!string.IsNullOrWhiteSpace(workspace))
            {
                session.WorkspacePath = workspace;
                session.WorkspaceId = workspaceId;
            }
            if (session.Title == "New Chat" && !string.IsNullOrWhiteSpace(typedPrompt))
            {
                session.Title = AgentText.BuildTitle(typedPrompt);
            }
            session.UpdatedAtUtc = DateTime.UtcNow;
            await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        }

        var (approvedPlanPath, approvedPlanContent, isApprovedPlanExecution) =
            await _planTurnHandler.ResolveApprovedPlanAsync(request, mode, session, workspace, ct);

        return new AgentTurnState
        {
            Request = request,
            Settings = settings,
            UserPromptText = userPromptText,
            Workspace = workspace,
            OpenWorkspace = openWorkspace,
            Mode = mode,
            PermissionMode = permissionMode,
            Provider = provider,
            ApiKey = apiKey,
            ModelId = modelId,
            AvailableInputBudget = availableInputBudget,
            MaxOutputTokens = maxOutputTokens,
            Session = session,
            ThinkingLevel = thinkingLevel,
            TurnStopwatch = turnStopwatch,
            ApprovedPlanPath = approvedPlanPath,
            ApprovedPlanContent = approvedPlanContent,
            IsApprovedPlanExecution = isApprovedPlanExecution,
            Todos = TodoListText.CurrentList(session.Messages)?.ToList(),
            SlashCommand = slashCommand,
            SetupNotices = setupNotices,
            SetupMs = turnStopwatch.ElapsedMilliseconds
        };
    }

    /// <summary>
    /// A request names a stored workspace by id, or (older clients) a single folder by path; a folder is
    /// mapped to its single-root workspace so the session can be bound to it.
    /// </summary>
    private async Task<(Workspace Workspace, bool IsStored)> ResolveWorkspaceAsync(
        ChatTurnRequest request,
        AppSettings settings,
        CancellationToken ct)
    {
        if (request.Background is { } background)
        {
            return (background.Workspace, false);
        }

        if (!string.IsNullOrWhiteSpace(request.WorkspaceId))
        {
            var byId = await _workspaceRepository.GetAsync(request.WorkspaceId, ct)
                ?? throw new InvalidOperationException($"Workspace '{request.WorkspaceId}' not found.");
            return (byId, true);
        }

        var path = !string.IsNullOrWhiteSpace(request.WorkspacePath)
            ? request.WorkspacePath
            : settings.ActiveWorkspacePath;

        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            // Nothing to store: no folder, or one that does not exist (tools will report it).
            return (Workspace.SingleRoot(path), false);
        }

        var stored = await _workspaceRepository.GetOrCreateForPathAsync(path, ct);

        // Keep the folder spelled the way the client sent it; the stored workspace only provides identity.
        var requested = Workspace.SingleRoot(path);
        requested.Id = stored.Id;
        requested.Name = stored.Name;
        requested.Roots[0].Id = stored.Roots[0].Id;
        requested.Roots[0].Name = stored.Roots[0].Name;
        return (requested, true);
    }

    /// <summary>Step 2: builds workspace context, the user message, the system prompt and the main agent job.</summary>
    public async Task PrepareContextAndJobAsync(AgentTurnState state, CancellationToken ct = default)
    {
        var resolvedRefs = await _contextAssembler.BuildWorkspaceContextAsync(state, ct);

        state.UserMessage = new ChatMessage
        {
            SessionId = state.Session.Id,
            Role = "user",
            // A command invocation is shown as typed; the model receives the expansion (see PriorMessageFormatter).
            Content = state.SlashCommand is null ? state.UserPromptText : state.Request.UserPrompt ?? string.Empty,
            ExpandedContent = state.SlashCommand?.ExpandedText,
            ModeId = state.Mode.Id,
            ModelId = state.ModelId,
            ContextReferences = resolvedRefs,
            CreatedAtUtc = DateTime.UtcNow
        };
        state.Session.Messages.Add(state.UserMessage);

        var promptParts = state.OpenWorkspace.Roots.Count > 0
            ? await _contextAssembler.BuildSystemPromptPartsAsync(state.Mode, state.OpenWorkspace, state.UserPromptText, ct)
            : await _contextAssembler.BuildSystemPromptPartsAsync(state.Mode, state.Workspace, state.UserPromptText, ct);
        state.ProjectRules = promptParts.ProjectRules;
        state.SystemPromptStableLength = promptParts.Stable.Length;
        state.SystemPrompt = promptParts.Full
            + WorkspacePromptSection.Build(state.OpenWorkspace)
            + await _planTurnHandler.BeginApprovedPlanExecutionAsync(state, ct);

        state.MainJob = (state.Request.Background is { } background ? _multiAgentManager.GetJob(background.JobId) : null)
            ?? _multiAgentManager.CreateJob(
            $"{state.Mode.Name}: {AgentText.BuildTitle(state.Request.UserPrompt ?? string.Empty)}",
            state.Mode.Name,
            state.UserPromptText,
            state.Mode.Id,
            state.ModelId,
            state.Session.Id);
        state.LinkedCt = _multiAgentManager.GetJobToken(state.MainJob.Id, ct);
    }

    /// <summary>Step 3: builds the conversation, resolves the permitted tools and the iteration budget.</summary>
    public async Task PrepareConversationAsync(AgentTurnState state, string multitaskSynthesisContext)
    {
        state.LlmMessages = await _historyBuilder.BuildAsync(
            state.Session,
            state.Workspace,
            state.SystemPrompt,
            state.EnrichedContext,
            multitaskSynthesisContext,
            state.AvailableInputBudget,
            state.IsApprovedPlanExecution,
            state.SystemPromptStableLength,
            state.LinkedCt);
        // The to-do list changes from turn to turn, so it rides on the final user message and never on the
        // cached system prompt prefix. It comes from stored structured state, so a compaction cannot drop it.
        var todoBlock = TodoListText.BuildPromptBlock(state.Todos);
        if (todoBlock.Length > 0 && state.LlmMessages.Count > 0 && state.LlmMessages[^1].Role == "user")
        {
            state.LlmMessages[^1] = state.LlmMessages[^1] with { Content = todoBlock + state.LlmMessages[^1].Content };
        }
        state.InitialMessageCount = state.LlmMessages.Count;
        state.ContextUsedTokens = _historyBuilder.EstimateMessagesTokens(state.LlmMessages);

        var modelProfile = ModelCapabilityService.ResolveProfile(state.Provider, state.ModelId);
        state.PermittedTools = modelProfile.SupportsTools
            ? _toolBroker.GetPermittedTools(state.Mode, state.Settings, state.OpenWorkspace).ToList()
            : new List<LlmToolDefinition>();
        state.LlmClient = _llmClientFactory.CreateClient(state.Provider.Kind);

        int configuredMaxIterations = Math.Clamp(state.Settings.MaxToolIterations, 4, 40);
        state.MaxIterations = Math.Min(state.HardMaxIterations, state.IsApprovedPlanExecution
            ? Math.Max(configuredMaxIterations, 40)
            : Math.Max(configuredMaxIterations, 18));
        state.ApprovedPlanCreated = state.IsApprovedPlanExecution && state.ApprovedPlanPath is not null;
    }
}
