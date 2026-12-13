import type { ProviderViewDto } from '../types/api';
import { requestJson } from './http';

export const providersApi = {
  getProviders: () => requestJson<ProviderViewDto[]>('/models/providers'),
  saveProvider: (provider: Record<string, unknown>, rawApiKey?: string | null) =>
    requestJson<ProviderViewDto>('/models/providers', {
      method: 'POST',
      body: JSON.stringify({ provider, rawApiKey })
    }),
  deleteProvider: (id: string) =>
    requestJson<void>(`/models/providers/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  discoverModels: (id: string) =>
    requestJson<ProviderViewDto>(`/models/providers/${encodeURIComponent(id)}/discover`, { method: 'POST' }),
  testProvider: (id: string, modelId?: string) =>
    requestJson<{ success: boolean; message: string; latencyMs: number }>(
      `/models/providers/${encodeURIComponent(id)}/test${modelId ? `?modelId=${encodeURIComponent(modelId)}` : ''}`,
      { method: 'POST' }
    )
};
