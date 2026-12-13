import React, { useState } from 'react';
import { ArrowRight, Brain, Plus, Settings2, Square } from 'lucide-react';
import type { ModeProfile, ProviderViewDto } from '../../../types/api';
import { buildModelOptions, findModelOption } from '../modelOptions';
import type { ThinkingLevel } from '../types';
import { ModelPicker } from './ModelPicker';
import { ModePicker } from './ModePicker';

export interface ComposerToolbarProps {
  providers: ProviderViewDto[];
  selectedProviderId: string;
  selectedModelId: string;
  onSelectModel: (providerId: string, modelId: string) => void;
  modes: ModeProfile[];
  selectedModeId: string;
  onSelectMode: (modeId: string) => void;
  onOpenModelStudio: () => void;
  isStreaming: boolean;
  canSend: boolean;
  onSend: () => void;
  onStop: () => void;
  onToggleMenu: () => void;
}

/** Bottom row of the composer: context menu button, model / thinking / mode pickers and send / stop. */
export const ComposerToolbar: React.FC<ComposerToolbarProps> = ({
  providers,
  selectedProviderId,
  selectedModelId,
  onSelectModel,
  modes,
  selectedModeId,
  onSelectMode,
  onOpenModelStudio,
  isStreaming,
  canSend,
  onSend,
  onStop,
  onToggleMenu
}) => {
  const [thinkingLevel, setThinkingLevel] = useState<ThinkingLevel>('medium');
  const activeModelMeta = findModelOption(buildModelOptions(providers), selectedProviderId, selectedModelId);

  return (
    <div className="composer-toolbar">
      <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap' }}>
        <button
          className="icon-btn"
          style={{
            color: '#d1d1d6',
            background: 'rgba(255,255,255,0.06)',
            borderRadius: '50%',
            width: 26,
            height: 26
          }}
          title="Bağlam (@dosya, @Git) ve /skill aksiyonları ekle"
          aria-label="Bağlam (@dosya, @Git) ve /skill aksiyonları ekle"
          onClick={() => onToggleMenu()}
        >
          <Plus size={14} />
        </button>

        <ModelPicker
          providers={providers}
          selectedProviderId={selectedProviderId}
          selectedModelId={selectedModelId}
          onSelect={onSelectModel}
        />

        <div className="composer-pill-group" title="Thinking / Reasoning Seviyesi">
          <Brain size={11} color="#bf5af2" />
          <select
            className="ghost-select"
            style={{ color: '#d9a7ff', fontSize: 11 }}
            aria-label="Thinking / Reasoning Seviyesi"
            value={thinkingLevel}
            onChange={(e) => setThinkingLevel(e.target.value as ThinkingLevel)}
          >
            <option value="off">Off</option>
            <option value="low">Low</option>
            <option value="medium">Medium</option>
            <option value="high">High</option>
          </select>
        </div>

        <span
          className="chip"
          style={{
            fontSize: 10.5,
            fontWeight: 500,
            padding: '2px 8px',
            background: activeModelMeta?.supportsVision ? 'rgba(10, 132, 255, 0.15)' : 'rgba(255, 255, 255, 0.04)',
            color: activeModelMeta?.supportsVision ? '#64d2ff' : '#8e8e93',
            borderColor: activeModelMeta?.supportsVision ? 'rgba(100, 210, 255, 0.35)' : 'rgba(255, 255, 255, 0.08)'
          }}
          title={
            activeModelMeta?.supportsVision
              ? 'Bu model görsel okumayı (Vision) destekliyor'
              : 'Bu model yalnızca metin (Vision kapalı)'
          }
        >
          {activeModelMeta?.supportsVision ? '👁 Vision' : 'Text'}
        </span>

        <ModePicker modes={modes} selectedModeId={selectedModeId} onSelect={onSelectMode} />

        <button
          className="icon-btn"
          style={{ color: '#8e8e93' }}
          title="Model Studio & API Ayarları"
          aria-label="Model Studio & API Ayarları"
          onClick={onOpenModelStudio}
        >
          <Settings2 size={13} />
        </button>
      </div>

      {isStreaming ? (
        <button className="send-circle-btn stop" onClick={onStop} title="Durdur (Stop)" aria-label="Durdur (Stop)">
          <Square size={11} fill="#ef4444" />
        </button>
      ) : (
        <button
          className={`send-circle-btn ${canSend ? 'ready' : ''}`}
          onClick={onSend}
          disabled={!canSend}
          title="Gönder (Enter)"
          aria-label="Gönder (Enter)"
        >
          <ArrowRight size={15} />
        </button>
      )}
    </div>
  );
};
