import type { ProviderViewDto } from '../../types/api';

export interface ModelOption {
  providerId: string;
  providerName: string;
  modelId: string;
  label: string;
  supportsVision: boolean;
  supportsTools: boolean;
}

/**
 * Flattens the models of all enabled providers. A provider without a discovered model list contributes its
 * default model (assumed text-only with tool support).
 */
export function buildModelOptions(providers: ProviderViewDto[]): ModelOption[] {
  const allModelOptions: ModelOption[] = [];
  for (const p of providers.filter((x) => x.isEnabled)) {
    if (p.models.length > 0) {
      for (const m of p.models) {
        allModelOptions.push({
          providerId: p.id,
          providerName: p.name,
          modelId: m.id,
          label: m.id,
          supportsVision: m.supportsVision,
          supportsTools: m.supportsTools
        });
      }
    } else if (p.defaultModel) {
      allModelOptions.push({
        providerId: p.id,
        providerName: p.name,
        modelId: p.defaultModel,
        label: p.defaultModel,
        supportsVision: false,
        supportsTools: true
      });
    }
  }
  return allModelOptions;
}

export function findModelOption(options: ModelOption[], providerId: string, modelId: string): ModelOption | undefined {
  return options.find((o) => o.providerId === providerId && o.modelId === modelId);
}
