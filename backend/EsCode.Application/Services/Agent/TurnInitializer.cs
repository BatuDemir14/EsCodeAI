using System.Diagnostics;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;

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
        IWorkspaceRepository workspaceRepository)
    {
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
        var userPromptText = request.UserPrompt ?? string.Empty;
        var (openWorkspace, isStoredWorkspace) = await ResolveWorkspaceAsync(request, settings, ct);
        var workspace = openWorkspace.Roots.FirstOrDefault()?.Path ?? string.Empty;
        var workspaceId = isStoredWorkspace ? openWorkspace.Id : null;

        var mode = await _modePolicyService.GetModeAsync(request.ModeId, ct);

        var (provider, apiKey, modelId) = await _providerModelResolver.ResolveAsync(
            request.ProviderId ?? mode.PreferredProviderId,
            request.ModelId ?? mode.PreferredModelId,
            settings,
            ct);

        var (availableInputBudget, maxOutputTokens) = TokenBudgetCalculator.Resolve(provider, modelId, settings);
        var thinkingLevel = ThinkingLevels.Parse(request.ThinkingLevel);
        availableInputBudget = TokenBudgetCalculator.ReserveForThinking(availableInputBudget, thinkingLevel);

        var session = await _chatRepository.GetSessionAsync(request.SessionId, ct);
        if (session is null)
        {
            session = new ChatSession
            {
                Id = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId,
                Title = AgentText.BuildTitle(userPromptText),
                WorkspacePath = workspace,
                WorkspaceId = workspaceId,
                ActiveModeId = mode.Id,
                ProviderId = provider.Id,
                ModelId = modelId
            };
            await _chatRepository.CreateOrUpdateSessionAsync(session, ct);
        }
        else
        {
            session.ActiveModeId = mode.Id;
            session.ProviderId = provider.Id;
            session.ModelId = modelId;
            if (!string.IsNullOrWhiteSpace(workspace))
            {
                session.WorkspacePath = workspace;
                session.WorkspaceId = workspaceId;
            }
            if (session.Title == "New Chat" && !string.IsNullOrWhiteSpace(userPromptText))
            {
                session.Title = AgentText.BuildTitle(userPromptText);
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
            Content = state.UserPromptText,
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

        state.MainJob = _multiAgentManager.CreateJob(
            $"{state.Mode.Name}: {AgentText.BuildTitle(state.UserPromptText)}",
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
        state.InitialMessageCount = state.LlmMessages.Count;
        state.ContextUsedTokens = _historyBuilder.EstimateMessagesTokens(state.LlmMessages);

        var modelProfile = ModelCapabilityService.ResolveProfile(state.Provider, state.ModelId);
        state.PermittedTools = modelProfile.SupportsTools
            ? _toolBroker.GetPermittedTools(state.Mode, state.Settings).ToList()
            : new List<LlmToolDefinition>();
        state.LlmClient = _llmClientFactory.CreateClient(state.Provider.Kind);

        int configuredMaxIterations = Math.Clamp(state.Settings.MaxToolIterations, 4, 40);
        state.MaxIterations = Math.Min(state.HardMaxIterations, state.IsApprovedPlanExecution
            ? Math.Max(configuredMaxIterations, 40)
            : Math.Max(configuredMaxIterations, 18));
        state.ApprovedPlanCreated = state.IsApprovedPlanExecution && state.ApprovedPlanPath is not null;
    }
}
