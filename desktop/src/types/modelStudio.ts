/** What the backend knows about one model of a provider beyond its id and prices (Model Studio). */
export interface ModelStatusFields {
  /** True once the user edited the context window or max output; documented defaults never overwrite it. */
  limitsUserSet?: boolean;
  /** The provider answered 404 "model not found / not available" for this model. */
  isUnavailable?: boolean;
  /** Provider text of that 404 (truncated). */
  unavailableReason?: string | null;
}

/** Provider options of the live-test fixes. */
export interface ProviderOptionFields {
  /** Model of the same provider tried once when a call stays overloaded (503); empty = off. */
  fallbackModel?: string | null;
  /** Free tier: cost estimates are 0 unless a model has its own price. */
  isFreeTier?: boolean;
}

/** Provider and model of a failed call (set on `ModelUnavailable` errors), for the "Listeyi yenile" action. */
export interface ErrorModelRef {
  providerId?: string | null;
  modelId?: string | null;
}

/** Wait for the provider's first byte (seconds, 15-600, default 120); thinking turns wait longer. */
export interface LlmTimeoutSettingsFields {
  llmFirstByteTimeoutSeconds?: number;
}
