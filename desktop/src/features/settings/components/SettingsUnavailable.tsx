import React, { useState } from 'react';
import { RefreshCw, X } from 'lucide-react';
import { bootstrapApp } from '../../../app/bootstrap';
import { useEscapeKey } from '../../../shared/hooks/useEscapeKey';
import { useSettingsStore } from '../store';

/**
 * Shown instead of the settings dialog while the settings could not be read yet (the backend is still starting or not
 * reachable), so the Settings button never does nothing.
 */
export const SettingsUnavailable: React.FC<{ onClose: () => void }> = ({ onClose }) => {
  const connected = useSettingsStore((s) => s.backendConnected);
  const [busy, setBusy] = useState(false);
  useEscapeKey(onClose);

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        className="setting-card"
        style={{ width: 440, background: 'var(--bg-surface)' }}
        role="dialog"
        aria-modal="true"
        aria-label="Ayarlar"
      >
        <div className="setting-row">
          <strong style={{ fontSize: 15 }}>Ayarlar henüz yüklenemedi</strong>
          <button className="icon-btn" aria-label="Kapat" onClick={onClose}>
            <X size={16} />
          </button>
        </div>
        <p style={{ margin: 0, fontSize: 12.5, lineHeight: 1.55 }}>
          {connected
            ? 'EsCode sunucusu yanıt veriyor ama ayarlar okunamadı.'
            : 'EsCode sunucusuna (backend) henüz bağlanılamadı. İlk açılışta derleme sürdüğü için biraz zaman alabilir; uygulama arka planda bağlanmayı denemeye devam ediyor.'}
        </p>
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 12 }}>
          <button className="btn" onClick={onClose}>
            Kapat
          </button>
          <button
            className="btn btn-primary"
            disabled={busy}
            onClick={async () => {
              setBusy(true);
              try {
                await bootstrapApp(1);
              } finally {
                setBusy(false);
              }
            }}
          >
            <RefreshCw size={13} /> {busy ? 'Deneniyor…' : 'Tekrar dene'}
          </button>
        </div>
      </div>
    </div>
  );
};
