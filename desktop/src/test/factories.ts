import type { CodeIndexStatus } from '../features/codeIndex/types';
import type {
  AgentSkill,
  AppSettings,
  ChatSession,
  GitChangedFile,
  GitRootStatus,
  LlmModelInfo,
  ModeProfile,
  PendingDiffChange,
  PendingTerminalApproval,
  ProviderViewDto,
  ToolExecutionRecord,
  Workspace,
  WorkspaceNode,
  WorkspaceRoot
} from '../types/api';

export function makeTool(overrides: Partial<ToolExecutionRecord> = {}): ToolExecutionRecord {
  return {
    callId: 'call-1',
    toolName: 'read_file',
    argumentsJson: '{"path":"src/app.ts"}',
    resultContent: '',
    allowed: true,
    success: true,
    durationMs: 0,
    ...overrides
  };
}

export function makeDiff(overrides: Partial<PendingDiffChange> = {}): PendingDiffChange {
  return {
    id: 'diff-1',
    sessionId: 's1',
    workspacePath: '/ws',
    relativePath: 'src/app.ts',
    isNewFile: false,
    originalContent: 'a',
    proposedContent: 'b',
    originalSha256: 'x',
    proposedSha256: 'y',
    unifiedDiff: '',
    addedLines: 1,
    removedLines: 1,
    status: 0,
    createdAtUtc: '2026-01-01T00:00:00Z',
    ...overrides
  } as PendingDiffChange;
}

export function makeApproval(overrides: Partial<PendingTerminalApproval> = {}): PendingTerminalApproval {
  return { approvalId: 'ap-1', command: 'npm test', workingDirectory: '/ws', reason: 'mutating', ...overrides };
}

export function makeModel(id: string, overrides: Partial<LlmModelInfo> = {}): LlmModelInfo {
  return {
    id,
    displayName: id,
    providerId: 'p',
    contextWindow: 8000,
    maxOutputTokens: 1000,
    defaultTemperature: 0.2,
    supportsTools: true,
    supportsStreaming: true,
    supportsVision: false,
    ...overrides
  } as LlmModelInfo;
}

export function makeProvider(overrides: Partial<ProviderViewDto> = {}): ProviderViewDto {
  return {
    id: 'local',
    name: 'Local',
    kind: 0,
    baseUrl: 'http://127.0.0.1:1234/v1',
    hasApiKey: false,
    maskedApiKey: '',
    isLocal: true,
    isEnabled: true,
    defaultModel: '',
    models: [],
    ...overrides
  };
}

export function makeMode(id: string, name: string): ModeProfile {
  return {
    id,
    name,
    description: '',
    modeType: 0,
    permissions: 0,
    systemPrompt: '',
    isBuiltIn: true,
    shortcut: ''
  } as ModeProfile;
}

export function makeSkill(overrides: Partial<AgentSkill> = {}): AgentSkill {
  return {
    id: 'sk-1',
    slashCommand: 'review',
    name: 'Code Review',
    description: '',
    instructionsMarkdown: '',
    isEnabled: true,
    ...overrides
  };
}

export function makeSession(overrides: Partial<ChatSession> = {}): ChatSession {
  return {
    id: 's1',
    title: 'Session',
    workspacePath: '/ws',
    activeModeId: 'agent',
    providerId: 'local',
    modelId: 'm',
    createdAtUtc: '2026-01-01T00:00:00Z',
    updatedAtUtc: '2026-01-01T00:00:00Z',
    messages: [],
    ...overrides
  } as ChatSession;
}

export function makeSettings(overrides: Partial<AppSettings> = {}): AppSettings {
  return {
    activeWorkspacePath: '/ws',
    defaultProviderId: 'local',
    defaultModelId: 'm',
    defaultModeId: 'agent',
    theme: 'dark',
    showStatusBar: true,
    terminalApprovalPolicy: 'ask',
    commandAllowlist: [],
    commandDenylist: [],
    ignoredDirectories: [],
    ...overrides
  } as AppSettings;
}

export function makeRoot(name: string, overrides: Partial<WorkspaceRoot> = {}): WorkspaceRoot {
  return { id: `root-${name}`, name, path: `/ws/${name}`, ...overrides };
}

/** A stored workspace over the named roots (`/ws/<name>` each). */
export function makeWorkspace(rootNames: string[], overrides: Partial<Workspace> = {}): Workspace {
  return {
    id: 'ws-1',
    name: rootNames[0] ?? 'workspace',
    roots: rootNames.map((name) => makeRoot(name)),
    createdAtUtc: '2026-01-01T00:00:00Z',
    updatedAtUtc: '2026-01-01T00:00:00Z',
    ...overrides
  };
}

export function makeChange(relativePath: string, overrides: Partial<GitChangedFile> = {}): GitChangedFile {
  return { relativePath, indexStatus: ' ', workTreeStatus: 'M', isStaged: false, displayStatus: 'M', ...overrides };
}

/** Git state of the root `name` (a repository on `main` unless overridden). */
export function makeRepo(name: string, overrides: Partial<GitRootStatus> = {}): GitRootStatus {
  return {
    rootId: `root-${name}`,
    rootName: name,
    rootPath: `/ws/${name}`,
    isRepo: true,
    branch: 'main',
    ahead: 0,
    behind: 0,
    changes: [],
    branches: ['main'],
    recentCommits: [],
    remoteUrl: '',
    ...overrides
  };
}

/** Tree node; a node with children is a directory. */
export function makeNode(
  relativePath: string,
  children?: WorkspaceNode[],
  overrides: Partial<WorkspaceNode> = {}
): WorkspaceNode {
  return {
    name: relativePath.split('/').pop() ?? '',
    relativePath,
    isDirectory: Boolean(children),
    sizeBytes: 0,
    hasPendingDiff: false,
    children: children ?? [],
    ...overrides
  };
}

/** Code index status of a root; no index by default. */
export function makeIndexStatus(overrides: Partial<CodeIndexStatus> = {}): CodeIndexStatus {
  return {
    rootId: '',
    rootName: 'api',
    rootPath: '/ws/api',
    exists: false,
    state: 'none',
    fileCount: 0,
    symbolCount: 0,
    edgeCount: 0,
    lastUpdatedUtc: null,
    progressProcessed: 0,
    progressTotal: 0,
    error: null,
    warning: null,
    lastRun: null,
    ...overrides
  };
}
