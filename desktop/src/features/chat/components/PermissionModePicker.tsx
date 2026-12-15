import React from 'react';
import { ShieldAlert, ShieldCheck, ShieldQuestion, NotebookPen } from 'lucide-react';
import {
  PERMISSION_MODE_HINT,
  PERMISSION_MODE_LABEL,
  PERMISSION_PICKER_ORDER,
  type PermissionPickerValue
} from '../permissionModes';

interface PermissionModePickerProps {
  value: PermissionPickerValue;
  onSelect: (value: PermissionPickerValue) => void;
}

const COLOR: Record<PermissionPickerValue, string> = {
  ask: '#aeaeb2',
  accept_edits: '#64d2ff',
  auto: '#ffb340',
  plan: '#bf8cff'
};

const ICON: Record<PermissionPickerValue, React.ReactNode> = {
  ask: <ShieldQuestion size={12} aria-hidden />,
  accept_edits: <ShieldCheck size={12} aria-hidden />,
  auto: <ShieldAlert size={12} aria-hidden />,
  plan: <NotebookPen size={12} aria-hidden />
};

/** Permission mode of the session (issue #55); always visible in the composer, Shift+Tab cycles it. */
export const PermissionModePicker: React.FC<PermissionModePickerProps> = ({ value, onSelect }) => (
  <div
    className="composer-pill-group"
    data-permission-mode={value}
    title={`İzin kipi: ${PERMISSION_MODE_LABEL[value]} — ${PERMISSION_MODE_HINT[value]} (Shift+Tab ile değiştir)`}
    style={{ display: 'inline-flex', alignItems: 'center', gap: 3, color: COLOR[value] }}
  >
    {ICON[value]}
    <select
      className="ghost-select"
      aria-label="İzin kipi"
      style={{ color: COLOR[value], fontSize: 11 }}
      value={value}
      onChange={(e) => onSelect(e.target.value as PermissionPickerValue)}
    >
      {PERMISSION_PICKER_ORDER.map((v) => (
        <option key={v} value={v}>
          {PERMISSION_MODE_LABEL[v]}
        </option>
      ))}
    </select>
  </div>
);
