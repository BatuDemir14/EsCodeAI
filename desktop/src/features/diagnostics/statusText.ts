import type { DiagnosticSeverity, LanguageServerState, LanguageServerStatus } from '../../types/diagnostics';

const STATE_TEXT: Record<LanguageServerState, string> = {
  not_installed: 'kurulu değil',
  approval_required: 'onay gerekli',
  idle: 'beklemede',
  starting: 'başlatılıyor…',
  running: 'çalışıyor',
  stopped: 'durduruldu',
  failed: 'başlatılamadı'
};

/** Short Turkish label of a language server state ("çalışıyor", "onay gerekli" …). */
export function serverStateText(state: LanguageServerState): string {
  return STATE_TEXT[state] ?? state;
}

/** True when the user can start the server from the panel. */
export function canStartServer(status: LanguageServerStatus): boolean {
  return status.state === 'approval_required' || status.state === 'stopped' || status.state === 'failed';
}

export const SEVERITY_LABEL: Record<DiagnosticSeverity, string> = {
  error: 'Hata',
  warning: 'Uyarı',
  information: 'Bilgi',
  hint: 'İpucu'
};
