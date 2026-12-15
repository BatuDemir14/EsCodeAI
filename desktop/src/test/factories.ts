import type { CodeGraph, CodeGraphEdge, CodeGraphNode } from '../features/codeGraph/types';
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
import type { FileDiagnostic, LanguageServerStatus } from '../types/diagnostics';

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

export function makeGraphNode(id: string, overrides: Partial<CodeGraphNode> = {}): CodeGraphNode {
  const [root, path] = id.split(':');
  const file = path.slice(path.lastIndexOf('/') + 1);
  return {
    id,
    root,
    path,
    symbol: file.slice(0, file.indexOf('.')),
    kind: 'class',
    line: 3,
    depth: 1,
    seed: false,
    layerRule: 'directory services',
    ...overrides
  };
}

export function makeGraphEdge(from: string, to: string, overrides: Partial<CodeGraphEdge> = {}): CodeGraphEdge {
  return { from, to, kind: 'imports', crossRoot: false, target: './x', line: 1, ...overrides };
}

/** A small payment graph over two roots: a screen (UI), a controller (API), a service and a repository. */
export function makeGraph(overrides: Partial<CodeGraph> = {}): CodeGraph {
  const screen = makeGraphNode('mobil:src/screens/CheckoutScreen.tsx', {
    kind: 'function',
    layerRule: 'directory screens'
  });
  const controller = makeGraphNode('api:src/controllers/PaymentController.ts', { layerRule: 'directory controllers' });
  const service = makeGraphNode('api:src/services/PaymentService.ts', { seed: true, depth: 0, line: 4 });
  const repository = makeGraphNode('api:src/repositories/PaymentRepository.ts', {
    layerRule: 'directory repositories'
  });
  return {
    query: 'payment',
    indexed: true,
    unindexedRoots: [],
    layers: [
      { id: 'ui', label: 'UI', nodes: [screen] },
      { id: 'api', label: 'API', nodes: [controller] },
      { id: 'application', label: 'Application', nodes: [service] },
      { id: 'infrastructure', label: 'Infrastructure', nodes: [repository] }
    ],
    edges: [
      makeGraphEdge(controller.id, service.id, { target: '../services/PaymentService' }),
      makeGraphEdge(screen.id, service.id, { kind: 'calls', crossRoot: true, target: 'PaymentService', line: 6 }),
      makeGraphEdge(service.id, repository.id, { kind: 'references', target: 'PaymentRepository', line: 5 })
    ],
    truncated: { nodes: false, depth: false, seeds: false },
    depth: 2,
    maxNodes: 60,
    layersInferred: true,
    ...overrides
  };
}

/** A generated graph of `count` files spread over six layers, each file using the next two. */
export function makeLargeGraph(count: number): CodeGraph {
  const layerIds = ['ui', 'api', 'application', 'domain', 'infrastructure', 'tests'];
  const nodes = Array.from({ length: count }, (_, i) =>
    makeGraphNode(`api:src/${layerIds[i % layerIds.length]}/File${i}.ts`, { depth: 1 + (i % 3), seed: i < 8 })
  );
  return makeGraph({
    query: 'large',
    layers: layerIds.map((id, index) => ({
      id,
      label: id,
      nodes: nodes.filter((_, i) => i % layerIds.length === index)
    })),
    edges: nodes.flatMap((node, i) => [
      makeGraphEdge(node.id, nodes[(i + 1) % count].id, { kind: 'calls' }),
      makeGraphEdge(node.id, nodes[(i + 7) % count].id, { kind: 'references' })
    ])
  });
}

export function makeDiagnostic(overrides: Partial<FileDiagnostic> = {}): FileDiagnostic {
  return {
    line: 3,
    column: 7,
    endLine: 3,
    endColumn: 12,
    severity: 'error',
    message: "Type 'string' is not assignable to type 'number'.",
    source: 'typescript',
    code: '2322',
    ...overrides
  };
}

export function makeServerStatus(overrides: Partial<LanguageServerStatus> = {}): LanguageServerStatus {
  return {
    language: 'typescript',
    displayName: 'TypeScript',
    state: 'running',
    command: 'typescript-language-server --stdio',
    ...overrides
  };
}
