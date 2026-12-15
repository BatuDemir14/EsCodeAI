import { agentsApi } from './agentsApi';
import { chatApi } from './chatApi';
import { chatSessionsApi } from './chatSessionsApi';
import { customizeApi } from './customizeApi';
import { diffsApi } from './diffsApi';
import { gitApi } from './gitApi';
import { gitBulkApi } from './gitBulkApi';
import { mcpApi } from './mcpApi';
import { modesApi } from './modesApi';
import { providersApi } from './providersApi';
import { settingsApi } from './settingsApi';
import { terminalApi } from './terminalApi';
import { workspaceApi } from './workspaceApi';

/** Aggregated backend client. Endpoint groups live in their own modules under `services/`. */
export const apiClient = {
  ...settingsApi,
  ...providersApi,
  ...modesApi,
  ...workspaceApi,
  ...chatApi,
  ...chatSessionsApi,
  ...diffsApi,
  ...gitApi,
  ...gitBulkApi,
  ...terminalApi,
  ...customizeApi,
  ...agentsApi,
  ...mcpApi
};

export type ApiClient = typeof apiClient;
