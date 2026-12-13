import React from 'react';
import { Sparkles } from 'lucide-react';
import type { ProviderViewDto } from '../../../types/api';
import { buildModelOptions } from '../modelOptions';

interface ModelPickerProps {
  providers: ProviderViewDto[];
  selectedProviderId: string;
  selectedModelId: string;
  onSelect: (providerId: string, modelId: string) => void;
}

/** Model selector listing every model of the enabled providers. */
export const ModelPicker: React.FC<ModelPickerProps> = ({
  providers,
  selectedProviderId,
  selectedModelId,
  onSelect
}) => {
  const options = buildModelOptions(providers);
  return (
    <div className="composer-pill-group">
      <Sparkles size={12} color="#0a84ff" />
      <select
        className="ghost-select"
        style={{ maxWidth: 158 }}
        value={`${selectedProviderId}::${selectedModelId}`}
        onChange={(e) => {
          const [pid, mid] = e.target.value.split('::');
          if (pid && mid) onSelect(pid, mid);
        }}
        title="Aktif LLM Modeli"
        aria-label="Aktif LLM Modeli"
      >
        {options.map((opt) => (
          <option key={`${opt.providerId}::${opt.modelId}`} value={`${opt.providerId}::${opt.modelId}`}>
            {opt.label}
          </option>
        ))}
      </select>
    </div>
  );
};
