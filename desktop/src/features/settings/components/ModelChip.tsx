import React from 'react';
import { X } from 'lucide-react';
import type { LlmModelInfo } from '../../../types/api';

interface ModelChipProps {
  model: LlmModelInfo;
  onRemove: () => void;
  onClearUnavailable: () => void;
}

/** One registered model; a model the provider answered 404 for is marked "kullanılamıyor". */
export const ModelChip: React.FC<ModelChipProps> = ({ model: m, onRemove, onClearUnavailable }) => (
  <span
    className="chip"
    data-unavailable={m.isUnavailable ? 'true' : undefined}
    style={m.isUnavailable ? { color: 'var(--danger)', textDecoration: 'line-through' } : undefined}
    title={
      m.isUnavailable ? `Sağlayıcı bu modeli artık sunmuyor (404). ${m.unavailableReason ?? ''}`.trim() : undefined
    }
  >
    {m.id}
    {m.isUnavailable && (
      <button
        type="button"
        className="icon-btn"
        style={{ fontSize: 10, textDecoration: 'none' }}
        aria-label={`${m.id} kullanılamıyor işaretini kaldır`}
        title="İşareti kaldır (model yeniden denenecek)"
        onClick={onClearUnavailable}
      >
        kullanılamıyor ✕
      </button>
    )}
    <X size={10} style={{ cursor: 'pointer' }} aria-label={`${m.id} modelini kaldır`} onClick={onRemove} />
  </span>
);
