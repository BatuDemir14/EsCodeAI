/** Language-server diagnostics of the backend (`/api/diagnostics`). */

export type DiagnosticSeverity = 'error' | 'warning' | 'information' | 'hint';

export interface FileDiagnostic {
  /** 1-based, Monaco-ready. */
  line: number;
  column: number;
  endLine: number;
  endColumn: number;
  severity: DiagnosticSeverity;
  message: string;
  source?: string | null;
  code?: string | null;
}

export interface FileDiagnostics {
  /** Root-relative, forward slashes. */
  path: string;
  diagnostics: FileDiagnostic[];
}

export interface DiagnosticsSnapshot {
  workspacePath: string;
  files: FileDiagnostics[];
}

export type LanguageServerLanguage = 'typescript' | 'csharp';

export type LanguageServerState =
  'not_installed' | 'approval_required' | 'idle' | 'starting' | 'running' | 'stopped' | 'failed';

export interface LanguageServerStatus {
  language: LanguageServerLanguage;
  displayName: string;
  state: LanguageServerState;
  command: string;
  installHint?: string | null;
  message?: string | null;
}

export interface DiagnosticsStatus {
  workspacePath: string;
  servers: LanguageServerStatus[];
}

export type DiagnosticsStreamEvent =
  | { type: 'diagnostics'; workspacePath: string; path: string; diagnostics: FileDiagnostic[] }
  | { type: 'status'; workspacePath: string; servers: LanguageServerStatus[] };
