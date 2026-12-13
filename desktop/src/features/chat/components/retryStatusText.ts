import type { AgentRetryInfo } from '../../../types/api';

const REASON: Partial<Record<AgentRetryInfo['kind'], string>> = {
  RateLimit: 'İstek limiti doldu',
  Overloaded: 'Model sağlayıcısı yoğun',
  Network: 'Model sağlayıcısına ulaşılamadı'
};

/** One-line status shown while the backend waits before re-sending a failed model request. */
export function retryStatusText(retry: AgentRetryInfo): string {
  const reason = REASON[retry.kind] ?? 'İstek başarısız oldu';
  const seconds = Math.max(1, Math.round(retry.delaySeconds));
  return `${reason}, ${seconds} sn sonra yeniden denenecek (deneme ${retry.attempt}/${retry.maxAttempts})…`;
}
