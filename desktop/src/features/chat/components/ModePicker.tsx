import React from 'react';
import type { ModeProfile } from '../../../types/api';

interface ModePickerProps {
  modes: ModeProfile[];
  selectedModeId: string;
  onSelect: (modeId: string) => void;
}

/** Working mode selector (Agent / Plan / Debug / Multitask / Ask and custom modes). */
export const ModePicker: React.FC<ModePickerProps> = ({ modes, selectedModeId, onSelect }) => (
  <div className="composer-pill-group" title="Çalışma Modu (Agent / Plan / Debug / Multitask / Ask)">
    <select
      className="ghost-select"
      aria-label="Çalışma Modu"
      style={{ color: '#aeaeb2', fontSize: 11 }}
      value={selectedModeId}
      onChange={(e) => onSelect(e.target.value)}
    >
      {modes.map((m) => (
        <option key={m.id} value={m.id}>
          {m.name}
        </option>
      ))}
    </select>
  </div>
);
