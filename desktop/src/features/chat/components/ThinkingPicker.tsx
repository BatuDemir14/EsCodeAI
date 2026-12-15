import React from 'react';
import { Brain } from 'lucide-react';
import { THINKING_LEVELS } from '../thinking';
import type { ThinkingLevel } from '../types';

const LABELS: Record<ThinkingLevel, string> = { off: 'Off', low: 'Low', medium: 'Medium', high: 'High' };
const TITLE = 'Thinking / Reasoning Seviyesi';
const UNSUPPORTED_TITLE =
  'Bu model thinking / reasoning parametresini desteklemiyor; istekler parametresiz gönderiliyor.';

export interface ThinkingPickerProps {
  level: ThinkingLevel;
  onSelect: (level: ThinkingLevel) => void;
  /** The selected model rejected the thinking parameter: the selector is shown disabled at Off. */
  unsupported: boolean;
}

/** Thinking / reasoning level selector; the chosen level is sent with every chat turn. */
export const ThinkingPicker: React.FC<ThinkingPickerProps> = ({ level, onSelect, unsupported }) => (
  <div
    className="composer-pill-group"
    title={unsupported ? UNSUPPORTED_TITLE : TITLE}
    style={unsupported ? { opacity: 0.5 } : undefined}
  >
    <Brain size={11} color="#bf5af2" />
    <select
      className="ghost-select"
      style={{ color: '#d9a7ff', fontSize: 11 }}
      aria-label={TITLE}
      value={unsupported ? 'off' : level}
      disabled={unsupported}
      onChange={(e) => onSelect(e.target.value as ThinkingLevel)}
    >
      {THINKING_LEVELS.map((l) => (
        <option key={l} value={l}>
          {LABELS[l]}
        </option>
      ))}
    </select>
  </div>
);
