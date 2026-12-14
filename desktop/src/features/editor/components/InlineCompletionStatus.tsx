import React from 'react';
import { Sparkles } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import { useSettingsStore } from '../../settings/store';
import { inlineCompletionController } from '../inlineCompletion/instance';
import { useInlineCompletionStore } from '../inlineCompletion/store';

/** Status bar item: completion on / off / request running; a click switches it on or off. */
export const InlineCompletionStatus: React.FC = () => {
  const settings = useSettingsStore((s) => s.settings);
  const inFlight = useInlineCompletionStore((s) => s.requestInFlight);
  const enabled = settings?.inlineCompletionEnabled === true;
  const label = !enabled ? 'Kapalı' : inFlight ? 'İstek sürüyor…' : 'Açık';

  const toggle = () => {
    const current = useSettingsStore.getState().settings;
    if (!current) return;
    if (enabled) inlineCompletionController.dismiss();
    void useSettingsStore
      .getState()
      .saveSettings({ ...current, inlineCompletionEnabled: !enabled })
      .catch(() => undefined);
  };

  return (
    <span
      className="status-item"
      style={{ cursor: settings ? 'pointer' : 'default', opacity: enabled ? 1 : 0.7 }}
      title={enabled ? 'Satır içi tamamlamayı kapat' : 'Satır içi tamamlamayı aç'}
      aria-label={`Satır içi tamamlama: ${label}`}
      {...pressable(toggle)}
    >
      <Sparkles size={12} color={enabled ? 'var(--accent)' : undefined} />
      Tamamlama: <strong>{label}</strong>
    </span>
  );
};
