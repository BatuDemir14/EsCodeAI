import React, { useEffect, useState } from 'react';
import { describeUpdateStatus } from './updateText';
import { useUpdateStatus } from './useUpdateStatus';

/** "Otomatik güncellemeler" row of the General settings. Only shown in the desktop app. */
export const UpdateSettings: React.FC = () => {
  const bridge = window.escodeDesktop?.updates;
  const { status } = useUpdateStatus();
  const [enabled, setEnabled] = useState<boolean | null>(null);

  useEffect(() => {
    if (!bridge) return;
    let alive = true;
    void bridge.isEnabled().then((v) => alive && setEnabled(v));
    return () => {
      alive = false;
    };
  }, [bridge]);

  if (!bridge || enabled === null) return null;

  const toggle = async (next: boolean) => {
    setEnabled(next);
    await bridge.setEnabled(next);
  };

  return (
    <div className="setting-row">
      <div>
        <strong>Otomatik güncellemeler</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Açılışta yeni sürümü denetler. İndirme ve kurulum yalnızca onayınızla yapılır.
          {status && <div data-testid="update-status">{describeUpdateStatus(status)}</div>}
        </div>
      </div>
      <input
        type="checkbox"
        aria-label="Otomatik güncellemeleri denetle"
        checked={enabled}
        onChange={(e) => void toggle(e.target.checked)}
      />
    </div>
  );
};
