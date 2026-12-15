import type { ModeProfile } from '../types/api';
import { requestJson } from './http';

export const modesApi = {
  getModes: () => requestJson<ModeProfile[]>('/modes'),
  saveMode: (mode: Partial<ModeProfile>) =>
    requestJson<ModeProfile>('/modes', { method: 'POST', body: JSON.stringify(mode) }),
  deleteMode: (id: string) => requestJson<void>(`/modes/${encodeURIComponent(id)}`, { method: 'DELETE' })
};
