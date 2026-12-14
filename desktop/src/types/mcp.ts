/** MCP client types (backend: /api/customize/mcp and /api/mcp). Kept out of api.ts, which is already large. */

export type McpTransport = 'stdio' | 'http';
export type McpApproval = 'ask' | 'always';
export type McpServerState = 'Stopped' | 'Starting' | 'Ready' | 'Failed' | 'AwaitingApproval';

export interface McpToolPolicy {
  approval: McpApproval;
  /** The user vouches that the tool only reads: only then is it offered in Plan and Ask modes. */
  readOnly: boolean;
}

/** A user-level server. Env and header values come back masked as {@link MCP_MASKED_VALUE}. */
export interface McpServerConfig {
  id: string;
  name: string;
  transport: McpTransport;
  command: string;
  args: string[];
  env: Record<string, string>;
  url: string;
  headers: Record<string, string>;
  isEnabled: boolean;
  toolPolicies: Record<string, McpToolPolicy>;
}

/** Placeholder for a stored secret; sending it back keeps the stored value. */
export const MCP_MASKED_VALUE = '********';

export interface McpToolInfo {
  name: string;
  exposedName: string | null;
  /** Untrusted text from the server: render as plain text only. */
  description: string;
  approval: McpApproval;
  readOnly: boolean;
  skippedReason: string | null;
}

export interface McpApprovalValue {
  name: string;
  value: string;
}

/** What the user approves before a workspace .mcp.json server may start. */
export interface McpApprovalRequest {
  transport: string;
  command: string;
  resolvedExecutable: string;
  runsProjectFile: boolean;
  args: string[];
  env: McpApprovalValue[];
  url: string;
  headers: McpApprovalValue[];
  configPath: string;
  fingerprint: string;
  previousPoliciesReset: boolean;
}

export interface McpServerStatus {
  key: string;
  name: string;
  source: 'user' | 'workspace';
  transport: string;
  isEnabled: boolean;
  state: McpServerState;
  error: string | null;
  tools: McpToolInfo[];
  restartCount: number;
  workspaceRoot: string | null;
  approval: McpApprovalRequest | null;
}
