/** Web search (`web_search` tool) settings: the `/api/web-search/settings` contract. */

export type WebSearchProviderId = 'none' | 'brave' | 'tavily';

/** What the backend returns. A saved API key is never sent back, not even masked. */
export interface WebSearchSettings {
  /** `none` = search is off. */
  provider: WebSearchProviderId;
  /** True when the chosen provider has a saved key, i.e. the agent is offered `web_search`. */
  enabled: boolean;
  /** Providers that have a saved key. */
  providersWithKey: WebSearchProviderId[];
  availableProviders: WebSearchProviderId[];
}

/** `apiKey`: null keeps the saved key, '' removes it, anything else replaces it. */
export interface SaveWebSearchSettingsRequest {
  provider: WebSearchProviderId;
  apiKey: string | null;
}

/** `web_fetch` domain approvals stored in the app settings. */
export interface WebFetchSettingsFields {
  /** Exact hosts (e.g. `docs.python.org`, no subdomain matching) the agent may read without asking ("always"). */
  webFetchAllowedDomains?: string[];
}
