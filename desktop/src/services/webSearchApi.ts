import type { SaveWebSearchSettingsRequest, WebSearchSettings } from '../types/webSearch';
import { requestJson } from './http';

export const webSearchApi = {
  getSettings: () => requestJson<WebSearchSettings>('/web-search/settings'),
  saveSettings: (body: SaveWebSearchSettingsRequest) =>
    requestJson<WebSearchSettings>('/web-search/settings', { method: 'PUT', body: JSON.stringify(body) })
};
