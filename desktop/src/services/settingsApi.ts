import type { AppSettings, AuditLogEntry } from '../types/api';
import { requestJson } from './http';

export const settingsApi = {
  checkHealth: () => requestJson<{ status: string; service: string }>('/health'),

  getSettings: () => requestJson<AppSettings>('/settings'),
  saveSettings: (settings: AppSettings) =>
    requestJson<AppSettings>('/settings', { method: 'PUT', body: JSON.stringify(settings) }),
  getAuditLogs: (limit = 80) => requestJson<AuditLogEntry[]>(`/settings/audit?limit=${limit}`)
};
